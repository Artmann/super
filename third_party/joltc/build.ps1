<#
  Builds joltc, the C API that JoltPhysicsSharp calls, as static WebAssembly libraries for a browser build of a game
  with physics. It writes lib/joltc.a and lib/libJolt.a beside this script, where src/Super.Build/Super.targets looks.

  It uses the Emscripten that .NET's wasm-tools workload links games with (dotnet workload install wasm-tools), so the
  libraries match the runtime they're linked into, and CMake and Ninja from the PATH or from Visual Studio. The build
  takes a few minutes and needs git and the network: joltc's CMake fetches Jolt itself.

  The revision is the joltc that JoltPhysicsSharp's version in src/Super.Physics/Super.Physics.csproj was made from.
  Change them together: joltc's later revisions changed functions the older JoltPhysicsSharp still calls.
#>
param(
  [string]$Out = (Join-Path $PSScriptRoot 'lib')
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$revision = 'b6057a04ce0bf01997c0cd8f6b34ca9a87f405d2'
$emscripten = '3.1.56'

$work = Join-Path $PSScriptRoot 'obj'
$source = Join-Path $work 'joltc'
$build = Join-Path $work 'build'

# The workload's Emscripten packs sit in the SDK's packs folder, one per host.
$sdkLine = (dotnet --list-sdks | Select-Object -Last 1)
$dotnetRoot = Split-Path ($sdkLine -replace '^.*\[(.*)\]$', '$1')
$host_ = if ($IsWindows) { 'win-x64' } elseif ($IsMacOS) { "osx-$([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant())" } else { 'linux-x64' }
function Find-Pack([string]$name) {
  $folder = Join-Path $dotnetRoot "packs/Microsoft.NET.Runtime.Emscripten.$emscripten.$name.$host_"
  if (-not (Test-Path $folder)) {
    return $null
  }
  return Join-Path (Get-ChildItem $folder | Sort-Object Name | Select-Object -Last 1).FullName 'tools'
}

$sdk = Find-Pack 'Sdk'
if (-not $sdk) {
  throw "No Emscripten $emscripten in $dotnetRoot/packs. Install it with: dotnet workload install wasm-tools"
}
$node = Find-Pack 'Node'
$python = Find-Pack 'Python'

$paths = @((Join-Path $sdk 'emscripten'), (Join-Path $sdk 'bin'))
if ($node) {
  $paths += Join-Path $node 'bin'
}
if ($python) {
  $paths += $python
  $env:EMSDK_PYTHON = Join-Path $python ($IsWindows ? 'python.exe' : 'bin/python3')
}

# CMake and Ninja from the PATH, or the ones Visual Studio carries.
if (-not (Get-Command cmake -ErrorAction SilentlyContinue) -or -not (Get-Command ninja -ErrorAction SilentlyContinue)) {
  if ($IsWindows) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $vs = & $vswhere -latest -prerelease -property installationPath
    $tools = Join-Path $vs 'Common7\IDE\CommonExtensions\Microsoft\CMake'
    $paths += (Join-Path $tools 'CMake\bin'), (Join-Path $tools 'Ninja')
  }
}
$env:PATH = ($paths + $env:PATH) -join [System.IO.Path]::PathSeparator

New-Item -ItemType Directory -Force $work | Out-Null

# Emscripten reads where its compiler and Node are from a config file, and keeps its built system libraries in a cache.
$nodeExe = if ($node) { (Get-ChildItem (Join-Path $node 'bin') -Filter ($IsWindows ? 'node.exe' : 'node')).FullName } else { (Get-Command node).Source }
$env:EM_CONFIG = Join-Path $work 'emconfig.py'
$env:EM_CACHE = Join-Path $work 'emcache'
@"
LLVM_ROOT = r'$(Join-Path $sdk 'bin')'
BINARYEN_ROOT = r'$sdk'
NODE_JS = r'$nodeExe'
"@ | Set-Content $env:EM_CONFIG

if (-not (Test-Path (Join-Path $source '.git'))) {
  git init --quiet $source
  git -C $source remote add origin https://github.com/amerkoleci/joltc.git
}
git -C $source fetch --quiet --depth 1 origin $revision
git -C $source checkout --quiet --force FETCH_HEAD

$emcmake = $IsWindows ? 'emcmake.bat' : 'emcmake'
& $emcmake cmake -S $source -B $build -G Ninja -DCMAKE_BUILD_TYPE=Distribution `
  -DJPH_BUILD_SHARED=OFF -DUSE_WASM_SIMD=ON -DJPH_SAMPLES=OFF -DJPH_BUILD_SAMPLES=OFF -DJPH_BUILD_TESTS=OFF `
  -DDEBUG_RENDERER_IN_DISTRIBUTION=OFF -DDEBUG_RENDERER_IN_DEBUG_AND_RELEASE=OFF
# Only the two libraries. joltc's tests are programs, and linking a program makes Emscripten build its system
# libraries, which fails on Windows when its cache is on another drive than the SDK, as on CI's runners.
cmake --build $build --target joltc Jolt

# The runtime names a P/Invoke's library after the file, and JoltPhysicsSharp imports "joltc", so libjoltc.a goes in
# as joltc.a. Under its own name every call fails with EntryPointNotFoundException.
New-Item -ItemType Directory -Force $Out | Out-Null
Copy-Item (Join-Path $build 'lib/libjoltc.a') (Join-Path $Out 'joltc.a') -Force
Copy-Item (Join-Path $build 'lib/libJolt.a') (Join-Path $Out 'libJolt.a') -Force
# Both are MIT licensed, and the package that carries the libraries carries the licenses with them.
Copy-Item (Join-Path $source 'LICENSE') (Join-Path $Out 'joltc-LICENSE.txt') -Force
Copy-Item (Join-Path $build '_deps/joltphysics-src/LICENSE') (Join-Path $Out 'jolt-LICENSE.txt') -Force
Set-Content (Join-Path $Out 'revision.txt') $revision
Get-ChildItem $Out | Select-Object Name, Length
