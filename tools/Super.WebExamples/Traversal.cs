using System.Security;

namespace Super.WebExamples;

/// <summary>
/// An MSBuild project that restores the examples' projects in one go, the way a solution does, then builds or
/// publishes them side by side. MSBuild builds a project they share once, and the others wait for it rather than race.
/// Restoring them one after another took three times as long, since each walked the engine's projects again.
/// </summary>
internal static class Traversal
{
    /// <summary>
    /// Publishing: the examples are trimmed together when SuperSharedTrim names their list, then the first example of
    /// each runtime, or every example when they don't share runtimes, is published in full. The others publish only
    /// their content, for the page that is made from their lead's.
    /// </summary>
    private const string PublishTargets = """
          <Target Name="Publish" DependsOnTargets="TrimTogether;ChooseLeads;PublishInFull" />
          <Target Name="TrimTogether" Condition="'$(SuperSharedTrim)' != ''">
            <MSBuild Projects="@(Example)" Targets="SuperTrimInputs" BuildInParallel="true" ContinueOnError="true">
              <Output TaskParameter="TargetOutputs" ItemName="TrimInput" />
            </MSBuild>
            <ItemGroup>
              <Trimmable Include="@(TrimInput->WithMetadataValue('SuperTrim', 'Settings'))" />
            </ItemGroup>
            <PropertyGroup>
              <TrimmableList>@(Trimmable)</TrimmableList>
              <TrimLead>$(TrimmableList.Split(';')[0])</TrimLead>
            </PropertyGroup>
            <MSBuild Projects="$(TrimLead)" Targets="SuperSharedTrim" Condition="'$(TrimLead)' != ''" ContinueOnError="true" />
          </Target>
          <!-- Once for each runtime: Outputs splits the examples by it, and the first of each is published in full. -->
          <Target Name="ChooseLeads" Outputs="%(Trimmable.Runtime)" Condition="'$(SuperSharedRuntime)' == 'true'">
            <PropertyGroup>
              <SameRuntime>@(Trimmable)</SameRuntime>
            </PropertyGroup>
            <ItemGroup>
              <Lead Include="$(SameRuntime.Split(';')[0])" />
            </ItemGroup>
            <Message Importance="high" Text="Runtime %(Trimmable.Runtime) %(Trimmable.Identity)" />
          </Target>
          <Target Name="PublishInFull">
            <ItemGroup>
              <Full Include="@(Lead)" />
              <Full Include="@(Example)" Condition="'$(SuperSharedRuntime)' != 'true'" />
            </ItemGroup>
            <MSBuild Projects="@(Full)" Targets="Publish" BuildInParallel="true" ContinueOnError="true" />
            <!-- The others' pages are made from a lead's, with their own content, which only a publish in full makes. -->
            <ItemGroup>
              <Borrower Include="@(Example)" Exclude="@(Full)" />
            </ItemGroup>
            <MSBuild Projects="@(Borrower)" Targets="SuperWebContent" BuildInParallel="true" ContinueOnError="true" />
          </Target>
        """;

    /// <summary>The project's text for these project files.</summary>
    public static string Of(IReadOnlyCollection<string> projects)
    {
        var items = string.Join(Environment.NewLine,
            projects.Select(project => $"    <Example Include=\"{SecurityElement.Escape(project)}\" />"));
        var restore = SecurityElement.Escape(string.Join(';', projects));
        return $"""
            <Project>
              <ItemGroup>
            {items}
              </ItemGroup>
              <PropertyGroup>
                <RestoreGraphProjectInput>{restore}</RestoreGraphProjectInput>
              </PropertyGroup>
              <Import Project="$(MSBuildToolsPath)\NuGet.targets" />
              <Target Name="Build">
                <MSBuild Projects="@(Example)" Targets="Build" BuildInParallel="true" ContinueOnError="true">
                  <Output TaskParameter="TargetOutputs" ItemName="Built" />
                </MSBuild>
                <Message Importance="high" Text="Built %(Built.MSBuildSourceProjectFile) -> %(Built.Identity)" />
              </Target>
            {PublishTargets}
            </Project>
            """;
    }
}
