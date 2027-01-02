# Changelog

## [4.6.0](https://github.com/Artmann/super/compare/v4.5.0...v4.6.0) (2027-01-02)


### Features

* capture one entity with what's under it over the game link ([#608](https://github.com/Artmann/super/issues/608)) ([4f04786](https://github.com/Artmann/super/commit/4f047864385e4994533c06aa2896eb3796009630))
* change only the fields a saved scene changed, and keep what the game set in the others ([#607](https://github.com/Artmann/super/issues/607)) ([7d9e51f](https://github.com/Artmann/super/commit/7d9e51f9950f6edd2e4890a03bbf0135ae7eb87a))
* free the data of generated meshes and textures after upload ([#611](https://github.com/Artmann/super/issues/611)) ([f35f2c9](https://github.com/Artmann/super/commit/f35f2c963dece7456e3bb160429fa3b27ed72ade))
* hold a physics body still over the game link, and drop or throw it ([#604](https://github.com/Artmann/super/issues/604)) ([be47503](https://github.com/Artmann/super/commit/be475032c31d7c53691a791399453ebeebd01729))
* name scene files .scene, and say what to call one that still ends in .json ([#592](https://github.com/Artmann/super/issues/592)) ([cec3f34](https://github.com/Artmann/super/commit/cec3f341dd12b89031d5bfcfa4823d2c07334d33))
* prefabs, things to place that have files of their own ([#595](https://github.com/Artmann/super/issues/595)) ([796a02d](https://github.com/Artmann/super/commit/796a02dad632a9557ca7b6d7835423e190291411))
* **rendering:** draw glass, particles and decals in picture cameras ([#596](https://github.com/Artmann/super/issues/596)) ([f1d1a19](https://github.com/Artmann/super/commit/f1d1a195b68fda34c03cd5dfc22cf0b6263053d0))
* **rendering:** free the targets and shadow maps of effects that are off ([#597](https://github.com/Artmann/super/issues/597)) ([59ff68b](https://github.com/Artmann/super/commit/59ff68be8e7a4ece64e7f16d149bd68e49c6efcf))
* **rendering:** scatter light through fog, so far things go soft and lamps glow ([9f659fa](https://github.com/Artmann/super/commit/9f659fab0aed5a885365cf7f0309981cf62d79a3))
* **rendering:** tell games when the lighting has settled ([3ecddf0](https://github.com/Artmann/super/commit/3ecddf0d81c8b2baf20dcb384ab0d6b1b0d6145e))
* **rendering:** tell the game why the GPU was lost before it exits ([#610](https://github.com/Artmann/super/issues/610)) ([5402f6f](https://github.com/Artmann/super/commit/5402f6f02b6b861660fdad3c3543662615d891ff))
* resize an inner game's picture while it plays on ([#593](https://github.com/Artmann/super/issues/593)) ([b4e08f2](https://github.com/Artmann/super/commit/b4e08f2ce9cfd7f1826a3fbbc1b317cec1ee3127))
* say on screen whether a saved change is in the running game ([09caa10](https://github.com/Artmann/super/commit/09caa10380af3ce410f56df6a33a98f123c88640))
* **scenes:** load a scene behind a cover until it is ready ([5410d70](https://github.com/Artmann/super/commit/5410d70962f8a9579c9e6f7b512990a9eb397c53))
* SUPER_RELOAD_LINE=off starts a game with the reload line hidden ([#602](https://github.com/Artmann/super/issues/602)) ([95a8d37](https://github.com/Artmann/super/commit/95a8d3799e2becf6b357913ab22cb3d3b93e30bc))
* take in scenes over the game link as soon as they're saved ([#606](https://github.com/Artmann/super/issues/606)) ([c1aacbd](https://github.com/Artmann/super/commit/c1aacbd9435523dd40bd753718715dfd21b08397))
* UserData can use generated JSON code, for Native AOT ([#594](https://github.com/Artmann/super/issues/594)) ([64ff979](https://github.com/Artmann/super/commit/64ff9797824d957df4eaa1e832738d1faecff22c))


### Bug Fixes

* **build:** let dotnet watch start a game that uses the settings' plain names ([f140064](https://github.com/Artmann/super/commit/f1400644e3b486f958ea40dacf637f165480cf52))
* **rendering:** keep sun shadows steady as the camera moves ([77d609c](https://github.com/Artmann/super/commit/77d609c9bd4a002a6750ab53c1d070c528ab42bf))
* **rendering:** stop soft sun shadows speckling at large shadow radii ([cf79136](https://github.com/Artmann/super/commit/cf791362359d3f15044d772814ba2ec7e4aebb6c))
* **ui:** grow the glyph sheet so large text shows every character ([#598](https://github.com/Artmann/super/issues/598)) ([f8c65a5](https://github.com/Artmann/super/commit/f8c65a5dc4d5e49ee37503c39ebc2435ba10370c))
* **ui:** keep a pressed control its size inside .Animations(false) ([#591](https://github.com/Artmann/super/issues/591)) ([932955c](https://github.com/Artmann/super/commit/932955cfdd7fa04b105b1323bd219770ab0f9bf3))


### Performance Improvements

* **rendering:** average and blur ambient occlusion at its own size ([#585](https://github.com/Artmann/super/issues/585)) ([a807f4c](https://github.com/Artmann/super/commit/a807f4c3b08a36a89137f9390b5ce9930e62a9c2))
* **rendering:** cut baked light from surfaces without a bake and pick a light's shadow casters once ([#586](https://github.com/Artmann/super/issues/586)) ([4816a3c](https://github.com/Artmann/super/commit/4816a3cb70f767321baa5533866264b46a363bd5))
* **rendering:** leave what a frame doesn't use out of the lighting pass ([#584](https://github.com/Artmann/super/issues/584)) ([f552f9a](https://github.com/Artmann/super/commit/f552f9a480aff26e2e320125815cced76599bb2f))
* **rendering:** skip copies and the finish pass where a frame doesn't need them ([#587](https://github.com/Artmann/super/issues/587)) ([3f1642e](https://github.com/Artmann/super/commit/3f1642ee2ab08e1f9ae54f4f1989a60d4dc948e4))

## [4.5.0](https://github.com/Artmann/super/compare/v4.4.0...v4.5.0) (2026-12-27)


### Features

* add world.TryGet and Without, and keep changes inside a query fast ([#538](https://github.com/Artmann/super/issues/538)) ([c327ebc](https://github.com/Artmann/super/commit/c327ebc32c9453d8aff841d8a48c44ee5e7cb337))
* **animation:** add constrained chain IK, foot placement and grip targets ([40a85e9](https://github.com/Artmann/super/commit/40a85e9e1a6b921145973ade2c2e3544a05d93cd))
* **animation:** add springs, inertial transitions and procedural gait planning ([dd7caec](https://github.com/Artmann/super/commit/dd7caec5e71a3f68704ef67defb6f13956308d0d))
* **animation:** blend morph targets from glTF and FBX files ([#550](https://github.com/Artmann/super/issues/550)) ([103f965](https://github.com/Artmann/super/commit/103f96564f6c5e9a1fb551a477468b7be79cad44))
* **animation:** keep the humanoid map in the cooked skeleton ([257d5f2](https://github.com/Artmann/super/commit/257d5f2a41e8d28ba82d7bb1e05a7b262cd2f458))
* **animation:** plant retargeted feet on the ground with leg IK at cook time ([b11d994](https://github.com/Artmann/super/commit/b11d99470a7d559827d8d103eaaa965f0badf04d))
* **animation:** run weighted pose modifiers per tick and enforce cooked rig limits ([54b9a67](https://github.com/Artmann/super/commit/54b9a67d279f42db0b7ee9397ae920f9d0949381))
* **audio:** add channel effects, reverb, snapshots, a compressor and a limiter ([bdf5013](https://github.com/Artmann/super/commit/bdf5013c73f6d0a779db74e86ccdb3853f64621b))
* **audio:** muffle placed sounds behind walls ([730047f](https://github.com/Artmann/super/commit/730047fda397130ac41767436302e4aa9b8b1cf6))
* **audio:** play for surround speakers and headphones ([13bd8c3](https://github.com/Artmann/super/commit/13bd8c3c709f874350e7c30cfce3a46abb0ab82b))
* change a running game over the link, and take its world away as a scene file ([#567](https://github.com/Artmann/super/issues/567)) ([8a669d9](https://github.com/Artmann/super/commit/8a669d9c630da93e46712d73c4ffcece176d833f))
* **content:** check a game's data with --check-content ([#540](https://github.com/Artmann/super/issues/540)) ([f5162fc](https://github.com/Artmann/super/commit/f5162fc2a96ee42e8087be8e4baa037c28c3ee47))
* **content:** check a game's own rules with --check-content ([#555](https://github.com/Artmann/super/issues/555)) ([52a8d3f](https://github.com/Artmann/super/commit/52a8d3f0cccb9e82f4e0d91312cc3f96397dd021))
* **content:** let a rule say how to fix what it finds ([#556](https://github.com/Artmann/super/issues/556)) ([6ec3e80](https://github.com/Artmann/super/commit/6ec3e80793ffd92417fd857fcec14aaf11ddbb63))
* **content:** read a cooked model's shape as a mesh ([#575](https://github.com/Artmann/super/issues/575)) ([e14bad3](https://github.com/Artmann/super/commit/e14bad3e1c0ca54a4962a79a1e29d2a50cabb367))
* **content:** say more about a field with attributes, and check number ranges ([#530](https://github.com/Artmann/super/issues/530)) ([d7c2cdc](https://github.com/Artmann/super/commit/d7c2cdca4848ee073763433861ac58f51f83e6b5))
* **content:** stack images made in code into a texture array ([#578](https://github.com/Artmann/super/issues/578)) ([67061ea](https://github.com/Artmann/super/commit/67061eaacd26596e9a04ae023701eedff26d5e1c))
* group a record's fields and say when one applies ([#536](https://github.com/Artmann/super/issues/536)) ([8b1ff7c](https://github.com/Artmann/super/commit/8b1ff7c56059486fc2746ada92fb9ae15f3473f4))
* keep the game's own frame rate while recording live play ([#524](https://github.com/Artmann/super/issues/524)) ([206dd2e](https://github.com/Artmann/super/commit/206dd2ee24d7bf950165c8e7f269d2c54e55d65b))
* layers — step-down APIs, self-running components, more in scene files ([#572](https://github.com/Artmann/super/issues/572)) ([208b7c8](https://github.com/Artmann/super/commit/208b7c82a00b479a34486d2445440889eaf0301a))
* let another program look inside a running game and pause it ([#564](https://github.com/Artmann/super/issues/564)) ([e4d6507](https://github.com/Artmann/super/commit/e4d65071656037f64143a3ffb7305a685849a7be))
* **physics:** collide with and pick a model's real shape, as a cooked mesh or hull ([#545](https://github.com/Artmann/super/issues/545)) ([e009785](https://github.com/Artmann/super/commit/e009785566e6ae2bdc9c79be3b3296181d0a8004))
* **rendering:** add tube lights and grayscale area emission masks ([#573](https://github.com/Artmann/super/issues/573)) ([2f0f9db](https://github.com/Artmann/super/commit/2f0f9db9c8f466d49bd3f1aba5e31bc75111da5d))
* **rendering:** bend puddle reflections with expanding rain rings ([15f1c99](https://github.com/Artmann/super/commit/15f1c99525db7c601b6d0dc7165d192396cc3c37))
* **rendering:** draw only when something changed, with Screen.DrawOnDemand ([#537](https://github.com/Artmann/super/issues/537)) ([8e17801](https://github.com/Artmann/super/commit/8e17801783b341a85634861132e73822fd255f00))
* **rendering:** eight shared frame texture slots for shaders ([#522](https://github.com/Artmann/super/issues/522)) ([076c73c](https://github.com/Artmann/super/commit/076c73cf9164f563c12bfe52655984a667845dec))
* **rendering:** fill screen reflection misses with Vulkan ray queries ([ee066a8](https://github.com/Artmann/super/commit/ee066a8b6b306a09da94338d968affce3d7865f4))
* **rendering:** filter subpixel specular highlights using normal variance ([#568](https://github.com/Artmann/super/issues/568)) ([844ad48](https://github.com/Artmann/super/commit/844ad481156e62dd0d5edf6619c32639b14906bd))
* **rendering:** light surfaces with one-sided rectangles and disks ([#571](https://github.com/Artmann/super/issues/571)) ([a2d5505](https://github.com/Artmann/super/commit/a2d5505a315ea898844670c68823a85b7d2270be))
* **rendering:** light the dirt on the lens with the bloom behind it ([#549](https://github.com/Artmann/super/issues/549)) ([b843b9f](https://github.com/Artmann/super/commit/b843b9f2299e0ea603a69b24727428ede96d40eb)), refs [#465](https://github.com/Artmann/super/issues/465)
* **rendering:** soften local shadows in fine volumetric fog grids ([#574](https://github.com/Artmann/super/issues/574)) ([9b2634c](https://github.com/Artmann/super/commit/9b2634c2f62068b0e7726aff78962ce76683bfbd))
* **rendition:** show the scene unlit and as wireframe ([#563](https://github.com/Artmann/super/issues/563)) ([aab4ee8](https://github.com/Artmann/super/commit/aab4ee8f4c3c72d3f1e84c02fcb8af6e05f98912))
* scale recorded videos to a chosen height ([#519](https://github.com/Artmann/super/issues/519)) ([5ca46ee](https://github.com/Artmann/super/commit/5ca46eeefa6ed3d76ac52fa297bc01e4aac400c6))
* **scenes:** write a scene as a JSON file ([#559](https://github.com/Artmann/super/issues/559)) ([ba0f5f7](https://github.com/Artmann/super/commit/ba0f5f77a92720219f00cdd41c359a53015613c2))
* **storybook:** show a guarded part that fails and is tried again ([#562](https://github.com/Artmann/super/issues/562)) ([233fbf4](https://github.com/Artmann/super/commit/233fbf4a1903628534e13bed9ebaa5f5c0e4c8c6))
* **ui:** let a text field filter its text before it shows ([#576](https://github.com/Artmann/super/issues/576)) ([b13c691](https://github.com/Artmann/super/commit/b13c691e3ce73a2ac80e0256da44847861352026))
* **ui:** let a text field select all of its text when it takes focus ([#565](https://github.com/Artmann/super/issues/565)) ([d39d49f](https://github.com/Artmann/super/commit/d39d49f3fa1644a047d9b4cf4f6929ba5e3ff2b5))
* **ui:** scroll multiline text fields with the wheel and a bar ([#577](https://github.com/Artmann/super/issues/577)) ([b513068](https://github.com/Artmann/super/commit/b51306809f84064bc65d2ba57acda42ad965ef15))
* **ui:** show another view when a part of the interface throws ([#558](https://github.com/Artmann/super/issues/558)) ([f345d5f](https://github.com/Artmann/super/commit/f345d5fe6e29bb7fe780a401546df64aa89d9598))
* **web:** unpack block-compressed textures on GPUs that can't read them ([#551](https://github.com/Artmann/super/issues/551)) ([ad14ab3](https://github.com/Artmann/super/commit/ad14ab353b1cd2520160ac0d4bd440c664113bd3))


### Bug Fixes

* delete copies of the cook tool unused for a day, not a week ([#525](https://github.com/Artmann/super/issues/525)) ([6ee1733](https://github.com/Artmann/super/commit/6ee1733847cf2dfac90811957d71eafad0709e58))
* **particles:** write a particle node's numbers the same way in every language ([#557](https://github.com/Artmann/super/issues/557)) ([5fbdd52](https://github.com/Artmann/super/commit/5fbdd52a4df0beccffb92c46e9aee083e98301c5))
* **rendering:** keep the overhead capture readable in the frame its targets grow ([#520](https://github.com/Artmann/super/issues/520)) ([6704b87](https://github.com/Artmann/super/commit/6704b87842c8a52eae07730bface9507e2adaab7))
* **rendering:** reduce reflection flashes on thin surfaces ([21b54a8](https://github.com/Artmann/super/commit/21b54a82e47a15a501e36f8c89ade3e9bc5971e4))
* **scenes:** close five gaps in following and reading scene files ([#561](https://github.com/Artmann/super/issues/561)) ([c0928a9](https://github.com/Artmann/super/commit/c0928a904916ecc7a00ea34f9bcdead114ec33f6))
* **ui:** keep editing while a key is held in a text field that shares its keys ([#531](https://github.com/Artmann/super/issues/531)) ([ce1ef4d](https://github.com/Artmann/super/commit/ce1ef4d1af17cbb734d2e115c802a5bb4f96cee4))
* **web:** say when the browser has WebGPU but not for this GPU ([6f42ada](https://github.com/Artmann/super/commit/6f42ada8977f1f71d5788b17d8d48c365bf60673))


### Performance Improvements

* **probes:** number only the blocks of probes that can win a place in the batch ([#547](https://github.com/Artmann/super/issues/547)) ([a907b06](https://github.com/Artmann/super/commit/a907b060f1333287a06bdd903b9528ef037bed39))
* **probes:** refresh rasterized light probes at a quarter of the budget once a scene stands still ([#546](https://github.com/Artmann/super/issues/546)) ([e7ba56d](https://github.com/Artmann/super/commit/e7ba56d26913bbf54060d7f3ae9447cd323d7c8b))
* record live play without waiting for the GPU or ffmpeg ([#523](https://github.com/Artmann/super/issues/523)) ([8085ce9](https://github.com/Artmann/super/commit/8085ce9d032f1970c73cff18a612a2840f3fa7e8))
* **rendering:** batch independently posed characters and benchmark 2,000 jumping jacks ([3383699](https://github.com/Artmann/super/commit/3383699044c847350142316ece030390b87dbbec))
* **rendering:** benchmark large scenes and remove steady-state draw allocations ([0884508](https://github.com/Artmann/super/commit/08845084061c473bacbe3bf064d1690c3bab5595))
* **rendering:** build Vulkan pipelines on background threads, so a first start is faster ([#526](https://github.com/Artmann/super/issues/526)) ([8168b05](https://github.com/Artmann/super/commit/8168b05c4177e6d5792f64c662176e7df43aa68e))
* **rendering:** measure the draws on another core while the light probes are planned ([15e4cb1](https://github.com/Artmann/super/commit/15e4cb16d7216920c45f9cd11f320b5cc61c3f22))
* **rendering:** pick the shadows' draws on other cores while the camera's are picked ([#548](https://github.com/Artmann/super/issues/548)) ([d9819af](https://github.com/Artmann/super/commit/d9819af36bf29ab7785ceac622c1a93262947cfc))
* **rendering:** skip effects and light probes in frames with nothing in their world ([#527](https://github.com/Artmann/super/issues/527)) ([6228f36](https://github.com/Artmann/super/commit/6228f36a616b28e5066c1e3133942fed672dd8d9))
* **rendering:** take fewer samples of light shadows while anti-aliasing averages them ([6608db2](https://github.com/Artmann/super/commit/6608db27327bca3b73c36895cb42bd7f2269d41a))

## [4.4.0](https://github.com/Artmann/super/compare/v4.3.0...v4.4.0) (2026-12-21)


### Features

* add tables, a search field and picking several rows in a list ([9a8c1a4](https://github.com/Artmann/super/commit/9a8c1a4deed53b67baee0b13d5e5826ca99665f4))
* give text fields a cleaner focus edge and a tinted fill ([#517](https://github.com/Artmann/super/issues/517)) ([e15fbea](https://github.com/Artmann/super/commit/e15fbea2cc506501fe0106e11726bcf29c313447))
* let a model have simpler levels of its own, cross-faded by distance ([c504c44](https://github.com/Artmann/super/commit/c504c44056172ad7f2bd6793a3f420d78b7eecf7)), refs [#503](https://github.com/Artmann/super/issues/503)
* pan limits, middle clicks and a wheel hook for PanZoom, and drags another input cancels ([#511](https://github.com/Artmann/super/issues/511)) ([f083c1d](https://github.com/Artmann/super/commit/f083c1da04bef1881f4e4261ddc28b07ac71bf0a))
* **ui:** a text field can clear on Escape, and its prompt starts after the caret ([#515](https://github.com/Artmann/super/issues/515)) ([cc11575](https://github.com/Artmann/super/commit/cc115756df5199eb289e2ae8935cc15fe24887a3))
* **ui:** slim, see-through scrollbars like a Mac's ([#518](https://github.com/Artmann/super/issues/518)) ([3ce3383](https://github.com/Artmann/super/commit/3ce338389f285db9cf30ebbc4845d4d8a76b683f))


### Bug Fixes

* keep one swapchain for a hidden window on a Retina Mac ([3f2de78](https://github.com/Artmann/super/commit/3f2de7875837cb81f023668e887759017c893247))
* light the clouds in reflections as the sky's, and as few of them ([88af8bd](https://github.com/Artmann/super/commit/88af8bd388bff3b60a8c5f6eb259a97170ecd44d)), refs [#498](https://github.com/Artmann/super/issues/498)
* sort a table again when a sort key changes, keep the picks' comparer and describe picked rows ([5e3f6bb](https://github.com/Artmann/super/commit/5e3f6bbab2b729d97691354edf636e97db9962c1))
* start a streamed ogg ambience anywhere without hanging the mixer ([981dcbd](https://github.com/Artmann/super/commit/981dcbd71b1745e0c6be96e9af99b8f1b11c3338)), refs [#484](https://github.com/Artmann/super/issues/484)
* **tests:** stop the browser smoke tests failing on Chrome's locked profile and network crashes ([#512](https://github.com/Artmann/super/issues/512)) ([9124bd1](https://github.com/Artmann/super/commit/9124bd101e884316b41d28e65f478d3a4e3c4f17))
* **ui:** keep popups open when only a canvas redraws ([#514](https://github.com/Artmann/super/issues/514)) ([e015ea1](https://github.com/Artmann/super/commit/e015ea1f0a0ccce222e98cc77a3ea466eb6debe3))
* wait for content before each frame of a browser shot ([1d1b148](https://github.com/Artmann/super/commit/1d1b148aac9931eb915a84b0f0532fc67f3987a2)), refs [#488](https://github.com/Artmann/super/issues/488)


### Performance Improvements

* check a fade's distances without formatting them ([f08951a](https://github.com/Artmann/super/commit/f08951a3a3468a30f662f6496f0a0e82de0a2466))
* leave unused screen effects and transitions out of the tonemap and finish ([b83c83a](https://github.com/Artmann/super/commit/b83c83ac5d583af934b371eec4970e60cddd5729)), refs [#504](https://github.com/Artmann/super/issues/504)

## [4.3.0](https://github.com/Artmann/super/compare/v4.2.0...v4.3.0) (2026-12-21)


### Features

* add per-draw visibility ranges ([869aea5](https://github.com/Artmann/super/commit/869aea5b426fdc408d1bfda0fed5babe8c9d89d6))
* add the Vista example ([5862514](https://github.com/Artmann/super/commit/5862514b328904159a245913a603aceffc58c27f))
* give the Archer pond a round shore, depth colour, wind ripples and a mud bank ([d898013](https://github.com/Artmann/super/commit/d898013b1c3793aa4cb9739a6b50aab9f3cf1543))
* inner games, a second game running inside the first and drawn into a picture ([#499](https://github.com/Artmann/super/issues/499)) ([f71b0e5](https://github.com/Artmann/super/commit/f71b0e572b767113a1d085c90d1110fe652d730b))
* measure a swap from a shared place ([8b08c95](https://github.com/Artmann/super/commit/8b08c951f68300d0a84c71c726d7f5770b695502))
* merge models into one far-away mesh ([411c3d4](https://github.com/Artmann/super/commit/411c3d4f9c0c7dce9421e34d117088f0caa6cd7c))
* occlusion culling for the window's camera ([#507](https://github.com/Artmann/super/issues/507)) ([b626439](https://github.com/Artmann/super/commit/b62643907d45c6e56388d77ac27d53fdd9fde88e))
* **rendering:** read a frame texture's texels exactly, and an image's pixels without uploading it ([#491](https://github.com/Artmann/super/issues/491)) ([eb1d0a5](https://github.com/Artmann/super/commit/eb1d0a5306a8c2ee9afc838c53a9e0cf4e45674f))
* **rendering:** sum point and spot lights at half resolution on flat matte surfaces ([#497](https://github.com/Artmann/super/issues/497)) ([814369c](https://github.com/Artmann/super/commit/814369ce2553df5d823955a78a8bbb9f3c76860c))
* shadow parts for surface shaders, a breeze and a pond in Archer ([e294531](https://github.com/Artmann/super/commit/e294531c96df8495e73909a2caac60d4094bdf30)), refs [#25](https://github.com/Artmann/super/issues/25)


### Bug Fixes

* **rendering:** run a game's transparent, mirror and compute shaders on Direct3D 12 ([#495](https://github.com/Artmann/super/issues/495)) ([1c7a3e6](https://github.com/Artmann/super/commit/1c7a3e60048ad95b7af2df413accd38f684e1b79))


### Performance Improvements

* **rendering:** shadows for every light when many overlap, and cheaper lighting under them ([#501](https://github.com/Artmann/super/issues/501)) ([ff749f0](https://github.com/Artmann/super/commit/ff749f0695376bd32553ca98f4e41966b368dff8))
* **rendering:** use less video memory ([#490](https://github.com/Artmann/super/issues/490)) ([ebc6087](https://github.com/Artmann/super/commit/ebc608724a8405fe688ab8e0c7ef20dfc1b8a4df))
* trace mask rays eight at a time and work graph nodes several values at once ([f09c05f](https://github.com/Artmann/super/commit/f09c05f2be47ace30b0275b43ecc0a1342361a35))

## [4.2.0](https://github.com/Artmann/super/compare/v4.1.1...v4.2.0) (2026-12-19)


### Features

* add a 100k simulated particle fountain to Dust ([ccc3f14](https://github.com/Artmann/super/commit/ccc3f14c3433ae2eccf3f769bf1ef17cd5f028ab))
* add curl noise, attraction, vortices, floors and hit and death events to simulated particles ([88ef32b](https://github.com/Artmann/super/commit/88ef32b27fa7844ba7693c48007e7bec1c3d128d))
* add motion blur, on by default, with cutscene shutters and camera cuts ([3654380](https://github.com/Artmann/super/commit/3654380d4a13fdc80b5a4a6e507818910b73ca7d)), refs [#22](https://github.com/Artmann/super/issues/22)
* add shot focus pulls and a tilt-shift look ([29c6141](https://github.com/Artmann/super/commit/29c614125fd8d4e5b39e03de5548c35e81dd9c46))
* add Simulated() and Rate to particle emitters ([de696cf](https://github.com/Artmann/super/commit/de696cfcfd103669f5d65ce7edc45e475537e2c2))
* add the Forge example ([25d18bd](https://github.com/Artmann/super/commit/25d18bd5b4f9b1d5d151f16788e636bd36ed27b5))
* add the Troupe example, playing one set of clips on three skeletons ([61361d2](https://github.com/Artmann/super/commit/61361d229b5050bad270bfe0ce77aa3690607d6f))
* after Vulkan crashes, the next auto start uses Direct3D 12 ([42960a5](https://github.com/Artmann/super/commit/42960a5690bea5f890ad9f5354d9fac264c7438c))
* **animation:** look at a target with a chain of joints ([05d80fe](https://github.com/Artmann/super/commit/05d80fe929883b6a6adf64af145f7f47d268e086))
* **animation:** sockets, named places on joints to attach things to ([92a8d20](https://github.com/Artmann/super/commit/92a8d200eb41ea73ec52c32d03ad2a9533b0631e))
* **animation:** view.Joint, a joint where the frame draws it, for things held in hand-drawn views ([2ab446f](https://github.com/Artmann/super/commit/2ab446f4bff615c3d54c9b0e7059deb01751ed51))
* **audio:** ambience zones, heard by how far the camera is into them ([fef0123](https://github.com/Artmann/super/commit/fef01239bbad09a3fc4c094bf4ecc2e4d1dae04f))
* choose the GPU backend with --gpu and the graphics profile ([c428a4d](https://github.com/Artmann/super/commit/c428a4dff23925a637a0a6270ae59e87c49a9ccb))
* compile simulated particle emitters into op lists ([ce82f5f](https://github.com/Artmann/super/commit/ce82f5f39814862421b3158d793ca6ae4263388e))
* cook photographed skies to BC6H and raise the table to 4096 textures ([02a0d32](https://github.com/Artmann/super/commit/02a0d3230e47d57291153e156818c4328eebef9c)), refs [#24](https://github.com/Artmann/super/issues/24)
* draw simulated particle pools sorted with glass ([530b0a2](https://github.com/Artmann/super/commit/530b0a242b58e694392bdc620e4519ab30893eab))
* draw simulated particles as models ([bf9fca9](https://github.com/Artmann/super/commit/bf9fca9a9c63716086ad97a965914b9da8d3fba2))
* draw simulated particles as ribbons ([19fcbd6](https://github.com/Artmann/super/commit/19fcbd61d475c5c547ba060d9334ee5af5ea24bb))
* fall back from Vulkan at start-up and start GLFW without its loader ([9773858](https://github.com/Artmann/super/commit/97738589fe860254eaff8138a2fd2b1f113189b2))
* give each emitter entity one simulated particle pool ([f43736e](https://github.com/Artmann/super/commit/f43736ef553850427be67f044aed514ba867d132))
* hand simulated particle layers to the renderer ([9d153a1](https://github.com/Artmann/super/commit/9d153a1e2d767ce6506aacac9c1b8e5c0085589e))
* keep a model's mesh packed, in an object models can share ([3f83dc6](https://github.com/Artmann/super/commit/3f83dc600668284ca1d4d5002ac463a274f5fd79))
* keep simulated particle pools and work out their steps ([4cc07fb](https://github.com/Artmann/super/commit/4cc07fb887bbe751456a76dc8033d2ccdcff4942))
* let a rule set the size of its baked masks, 512 by default ([8828744](https://github.com/Artmann/super/commit/8828744a2537fb2ce99dea0c0b7a097f989f28b0)), refs [#469](https://github.com/Artmann/super/issues/469)
* let simulated particles collide with the scene's depth and normals ([99a3fd0](https://github.com/Artmann/super/commit/99a3fd034e7b038ceb71d2c889049018fd5694da))
* pack a published game's content into a few compressed files ([85b1bd5](https://github.com/Artmann/super/commit/85b1bd5a5754cd318718b9883aa87298a612f8b8))
* port particle dice and nodes to the GPU ([9cdc853](https://github.com/Artmann/super/commit/9cdc853071047d6220e145fa1ca3486a0e0c5c56))
* publish natively for Windows on ARM ([bee1e1e](https://github.com/Artmann/super/commit/bee1e1e96a44c4158af33c2076220f7b72b5e698))
* **rendering:** let a draw swap a model's colour texture ([507c732](https://github.com/Artmann/super/commit/507c7326e8af04db65e20ea5d7b45dd5cb09bd69))
* **rendering:** light cookies for spot lights ([867cdfc](https://github.com/Artmann/super/commit/867cdfca2eed8cbec5872299ea06f2631597fa70))
* **rendition:** a Direct3D 12 device and swapchain that clear the window ([47dea89](https://github.com/Artmann/super/commit/47dea8950723300334b96ca8cfee22194e201e9e))
* **rendition:** build every desktop shader as DXIL for Direct3D 12 ([97e84ee](https://github.com/Artmann/super/commit/97e84eeaa62f09aef3e331a64f42a886828a66a4))
* **rendition:** Direct3D 12 resources, and validation counted on the device ([d472ea9](https://github.com/Artmann/super/commit/d472ea9eac0bdf3b6599d37c1edca5eff2f62477))
* **rendition:** draw on Direct3D 12: root signatures, bind groups and frames ([dc27d37](https://github.com/Artmann/super/commit/dc27d37534607ad3ad044aaac6d86f96dff9327a))
* **rendition:** indirect draws and compute on Direct3D 12; examples match Vulkan ([9aeed1b](https://github.com/Artmann/super/commit/9aeed1b3c8401740d29e1c2a322393b59e68bb0e))
* **rendition:** the material table as a layer interface, on Direct3D 12 with sampler kinds ([97574b6](https://github.com/Artmann/super/commit/97574b655db3bcc069cb32c6838b788bc433e4dc))
* retarget clips from another humanoid skeleton when cooking ([aa42191](https://github.com/Artmann/super/commit/aa42191d2845b8e6eaf2bc8188cbe9c4f9f005bf))
* show the GPU backend on its own row of the stats panel ([04a2c41](https://github.com/Artmann/super/commit/04a2c4101beb8943f2043461784817250ae8f70d))
* step simulated particle pools on the GPU ([be803fe](https://github.com/Artmann/super/commit/be803fe2157407f7e1d04fc491bf1c7c1314a2b8))
* upscale with TAA below a render scale of 1 ([9b1805f](https://github.com/Artmann/super/commit/9b1805fd88ac8bffdf2518e081c12a28c4102852))
* **views:** view.Pointer, the cursor as the frame starts ([#482](https://github.com/Artmann/super/issues/482)) ([a578c1e](https://github.com/Artmann/super/commit/a578c1eab2cca266169eeb81f045eed3046c1edf))


### Bug Fixes

* applying a graphics preset keeps the player's backend ([658b096](https://github.com/Artmann/super/commit/658b0960b4169bcac35a7a27f5fe8d5b4a58d83d))
* bake the Courtyard again for the new model format ([c64341e](https://github.com/Artmann/super/commit/c64341e73fc20f3cd6153422b68961aef1dc9943))
* capture probe faces two at a time with multiview, so heavy probes don't lose the GPU ([b5a561c](https://github.com/Artmann/super/commit/b5a561ceedab39166e8e2e1a69917479be7e801b)), refs [#341](https://github.com/Artmann/super/issues/341)
* give each draw of a shared key its own particle pool and restart after long jumps ([99f7474](https://github.com/Artmann/super/commit/99f7474bed9b958b3fa4e009b61f2dcf73d412a4))
* leave GPU-based validation off for the Direct3D 12 tests on WARP on ARM64, whose pixel JIT crashes with it ([87ade9b](https://github.com/Artmann/super/commit/87ade9ba79337a0733901e75ef915a820f1a9645))
* let the particle sort compile for WebGPU, which refused its barriers ([c6abba6](https://github.com/Artmann/super/commit/c6abba6257a61071295debd3d5a7dab7d60dab0e))
* load Assimp 6 on a Mac and on Linux, as on Windows, so clips cook to the same frames ([2a31e90](https://github.com/Artmann/super/commit/2a31e901b8ca50bdde6fe31093a2664ec5a82166))
* make only the model materials some part draws with, so destroying a model frees them all ([e5fc5ba](https://github.com/Artmann/super/commit/e5fc5ba52375849f3339b3d60df58b79a4334c03)), refs [#471](https://github.com/Artmann/super/issues/471)
* meter the Archer clearing so it isn't nearly black ([97d6a4e](https://github.com/Artmann/super/commit/97d6a4e45a1e546aba1a2059df7e1ea6ca058a05))
* publish the content of a gallery example that borrows another's runtime ([d9f6666](https://github.com/Artmann/super/commit/d9f66669c62fb5b5563548a7fc4d7acefa2d8911))
* read loose objects from a host that answers a missing pack index its own way ([26b5845](https://github.com/Artmann/super/commit/26b5845d7e078ac4fd19d6365d30ca138504800b))
* **rendering:** update the probes when a light cookie changes ([#487](https://github.com/Artmann/super/issues/487)) ([607dcbb](https://github.com/Artmann/super/commit/607dcbbf18dcff8459acb104db14695c03732373))
* **rendition:** don't throw from closing after the GPU device is lost ([fbde335](https://github.com/Artmann/super/commit/fbde335d7a64a3079c9c8da659a000e31915e5b6))
* **rendition:** free Vulkan's layer when its stores fail before taking the device ([54a211a](https://github.com/Artmann/super/commit/54a211a8398852018e7d5e61af435eb125038dc0))
* **rendition:** keep games that make shaders while playing on Vulkan under auto ([080f0cc](https://github.com/Artmann/super/commit/080f0cc9a5a13b0512b528bef9e168d31e6bc7c0))
* **rendition:** make the Direct3D 12 fallback recoverable and catch more Vulkan start failures ([eade7ea](https://github.com/Artmann/super/commit/eade7eac4288cc6ed16c9fc2b99872294059ba47))
* **rendition:** read Vulkan-only shaders from the list the build writes ([eeb381a](https://github.com/Artmann/super/commit/eeb381aed40fd651e59030fd808567c1caaf604c))
* **rendition:** stop swapping shaders once their checkout moves to another commit ([65033d0](https://github.com/Artmann/super/commit/65033d09bdfda8549a182830fdccf75bf9d2f3d3))
* ship the shader hashes a web page matches a desktop bake by ([d91d0df](https://github.com/Artmann/super/commit/d91d0df689df6701275bbd48a2f0db02bb0f5007))
* show a ribbon segment whichever way it runs from the camera ([bbe3fa0](https://github.com/Artmann/super/commit/bbe3fa00406fe5c1efd8d7d8ff38ab072fcf8877))
* stop the Showroom ceiling strip flickering by moving it out of the step ([3db971d](https://github.com/Artmann/super/commit/3db971d60a9e278ec475bed962c9226cc4a28f78))
* **test:** clear git's read-only flags before deleting the shader watch temp folder ([d544626](https://github.com/Artmann/super/commit/d544626414e90a89099d1808277ea587de638354))
* **test:** start GLFW once for the GPU test process ([0725eca](https://github.com/Artmann/super/commit/0725ecace5181402f9fca97407fa07dabdff0f46))


### Performance Improvements

* build only the shaders whose text or includes changed ([2424008](https://github.com/Artmann/super/commit/2424008fca4b57e376278848014462908de2bccc))
* choose a frame's probes from a short list of the likely best, so most frames don't split tens of thousands of numbers ([cc00898](https://github.com/Artmann/super/commit/cc0089812646f0a3d843e017fc001502f0c65d4b))
* compile the shaders with far fewer program launches ([55f0ca4](https://github.com/Artmann/super/commit/55f0ca4ffeb7748fcd1e07d53bd3e59678c10a57))
* draw a light batch of probes in one multiview pass, side by side in a strip the fold reads ([fdbe1b8](https://github.com/Artmann/super/commit/fdbe1b85d54e204ed2341e3a1aab68b346cb14e0))
* draw probe surfaces without holes with a pipeline that never discards, so hidden pixels go unshaded ([9927d26](https://github.com/Artmann/super/commit/9927d26ae54db7ad1770bd507f908afb0563e32d))
* find a probe's tile row in float instead of by integer division, which a GPU does in many steps ([2c7af61](https://github.com/Artmann/super/commit/2c7af61d4f840f0c23ddceef9704e6c879fbd70f))
* fold a probe's irradiance and depth texels in one walk over its samples ([5c7a209](https://github.com/Artmann/super/commit/5c7a209fd76086b4158e5049cfdb906cb259d419))
* fold each probe in four workgroups, one for its irradiance tile and three for its depth tile, so a frame's few probes fill the GPU ([0426e68](https://github.com/Artmann/super/commit/0426e68d80e1af3b8322b5fb0daed9dda369d8ac))
* halve every face of a cube's mip in one multiview pass instead of a pass a face ([5dd3787](https://github.com/Artmann/super/commit/5dd378735f353ffeb55bb13941b4d1c80ffd69f2))
* let MoltenVK turn a frame's commands into Metal on its own thread instead of the game's ([d0ce101](https://github.com/Artmann/super/commit/d0ce1014a6ce96ac53c855e2c834b5549f413021))
* let the backend picture tests wait 128 frames for the light probes, not 2,048 ([907ae0f](https://github.com/Artmann/super/commit/907ae0fce0e0c9b46887fd02fe1bc8cdfd4520bd))
* read last frame's placings in place, with one dictionary lookup a key where there were two ([3aff6e9](https://github.com/Artmann/super/commit/3aff6e9b4f75ad8a705f27fce67faac0f16ec20b))
* read the git commit without starting git, and recompile a live shader's stages side by side ([fbba326](https://github.com/Artmann/super/commit/fbba326a2b856c4730e6cb853ff83fa93459c2e0))
* **rendition:** lend textures across draws and stop allocating on the Direct3D 12 frame path ([dae828b](https://github.com/Artmann/super/commit/dae828b71409c25a62292f810d4d0e7871e25815))
* report the game thread's own CPU time in profiles, so a driver sleeping in a call isn't counted as work ([cf80c9e](https://github.com/Artmann/super/commit/cf80c9e70adba2d2e7a8da25faf664d07e3199e7))
* rerun only the material graphs a library change can reach ([c671b6b](https://github.com/Artmann/super/commit/c671b6be503eadbddec13e881bda9303287a6987))
* sort simulated particles in shared-memory blocks ([8f3fe9e](https://github.com/Artmann/super/commit/8f3fe9ec4d59b5f02b6443380153c6eeed56edb6))

## [4.1.1](https://github.com/Artmann/super/compare/v4.1.0...v4.1.1) (2026-12-16)


### Bug Fixes

* **web:** run without texture-formats-tier1 and tier2 ([73eab62](https://github.com/Artmann/super/commit/73eab62dde138ffad644ec1d050286635a68c998)), refs [#450](https://github.com/Artmann/super/issues/450)

## [4.1.0](https://github.com/Artmann/super/compare/v4.0.0...v4.1.0) (2026-12-16)


### Features

* add the Showroom example and emissive surfaces ([8a4871e](https://github.com/Artmann/super/commit/8a4871eda27573b6c58d47769f5fa4fb38e5f6a3))
* camera helpers for what is in view ([fdeb42e](https://github.com/Artmann/super/commit/fdeb42e9e081a6352a0c5bf692e070e5b7c4dbf9))
* **cook:** nearest filter for model textures ([#430](https://github.com/Artmann/super/issues/430)) ([30d8297](https://github.com/Artmann/super/commit/30d82972955f6eda0ae5ac6891f9571f315bcbec))
* **examples:** first-person walking and tennis balls in Banners ([f90f8c4](https://github.com/Artmann/super/commit/f90f8c414cfb7dbba117cf0945b7a94728669e5d))
* **examples:** put Banners in a closed light grey room lit from the ceiling ([af0e66a](https://github.com/Artmann/super/commit/af0e66ac4f379995177fae89a377f0e307650cdf))
* **examples:** ReefGpu, Reef's fish schooling in compute shaders ([28e7624](https://github.com/Artmann/super/commit/28e76240d0e56a075753a24dc8a7ed7a624f34c5))
* **examples:** wind strength and direction sliders in Banners ([385d111](https://github.com/Artmann/super/commit/385d11104129ec8f18051baf0ac2a63b853e9cc6))
* **input:** script mouse targets read at play time, and --record ends when the game quits ([#441](https://github.com/Artmann/super/issues/441)) ([699f1bc](https://github.com/Artmann/super/commit/699f1bc7d3dea3f06a44a7994cb1baaa8541944c))
* let a particle sprite start at a set angle ([#417](https://github.com/Artmann/super/issues/417)) ([fdfacb8](https://github.com/Artmann/super/commit/fdfacb8146de9604e6bbfedb9b99363c6aef47c6))
* let a surface shader take a share of the suns' light alone ([#416](https://github.com/Artmann/super/issues/416)) ([9476944](https://github.com/Artmann/super/commit/947694494b90e74ee7aae8bf27358098f07a01f8))
* **particles:** bounce, mesh emission, opacity keys, random ranges and flat, sharp and on-top sprites ([#418](https://github.com/Artmann/super/issues/418)) ([1893e43](https://github.com/Artmann/super/commit/1893e4338eb8b06318902cbf76fe8b8235bbb15c))
* **particles:** draw sprites over glass, and wobble each axis on its own ([#425](https://github.com/Artmann/super/issues/425)) ([b53dbdb](https://github.com/Artmann/super/commit/b53dbdbd6891ce2c78a0d497dff348abda3d5f4c))
* **particles:** each particle its own blend of two gradients ([#429](https://github.com/Artmann/super/issues/429)) ([9c577ba](https://github.com/Artmann/super/commit/9c577ba7312d28fb11c996bb0505fcf2afbb350f))
* **physics:** cloth collision layers and wind lift ([3b58608](https://github.com/Artmann/super/commit/3b58608e9c028de8e696c88f5121e70003deef81))
* **physics:** cloth fabrics, wind, drawing and the Banners example ([c37044e](https://github.com/Artmann/super/commit/c37044e13b020d94c7cea8750de405ad14570e8d))
* **physics:** cloth sheets that hang from an entity on Jolt soft bodies ([bd6808e](https://github.com/Artmann/super/commit/bd6808ede997fccca1d4c32c773716b70a06adfb))
* **physics:** gathered cloth and torn banners, with a carved, sunlit Banners scene ([d871b01](https://github.com/Artmann/super/commit/d871b013cade5807f785adf9b045e1db3754781e))
* **physics:** pointed sheets, thickness and edge ropes, and a modelled Banners scene ([7821b00](https://github.com/Artmann/super/commit/7821b00b1b77f6886a9a9737966418a2e2aa8b55))
* **profiling:** show CPU busy time and the wait for the GPU and display separately ([#422](https://github.com/Artmann/super/issues/422)) ([52c9281](https://github.com/Artmann/super/commit/52c92810767265054638cc3b614c4cda6d90948f))
* **rendering:** camera layers, always-drawn and picture-only models, size culling ([8a0a5ae](https://github.com/Artmann/super/commit/8a0a5aed173083c5f02608f1f39e55da21a5074e))
* **rendering:** cameras that draw into pictures ([65ab0dc](https://github.com/Artmann/super/commit/65ab0dc51da6499fa20bcd6f44cb9bb1172fb320))
* **rendering:** cull placed copies and pick their simpler versions on the GPU ([0786741](https://github.com/Artmann/super/commit/078674128e4a2f17134c61e1e9777494c47ffb33))
* **rendering:** draw picture cameras every few frames or on demand ([e57629f](https://github.com/Artmann/super/commit/e57629f96fcc10498ebd6a4881d13473664160ce))
* **rendering:** fade placed copies with distance, and skip last-frame writes for shadow copies ([e7710e3](https://github.com/Artmann/super/commit/e7710e36f8f4b6fc31e39a81b0a39128175adaf8))
* **rendering:** keep render targets in GPU memory when other programs crowd it, and show the memory budget ([#421](https://github.com/Artmann/super/issues/421)) ([c39684a](https://github.com/Artmann/super/commit/c39684adc215567064b817c9a568f102e988dc05))
* **rendering:** limit a reflection-source capture to a screen region, and skip redrawing an empty mirror ([#420](https://github.com/Artmann/super/issues/420)) ([3f7b277](https://github.com/Artmann/super/commit/3f7b277986c2d362f154bdb9c9ff21f2bd7d832a))
* **rendering:** picture cameras with their own quality, look and history ([d7bc21a](https://github.com/Artmann/super/commit/d7bc21a6d28c2a5ebeae4bacb8de3a490e02b21a))
* **rendering:** split screen, a second camera beside the game's own ([#442](https://github.com/Artmann/super/issues/442)) ([fba2f57](https://github.com/Artmann/super/commit/fba2f57d5daf8d28c005a02f25d0f04879c3a381))
* **rendering:** surface shaders with their own code in the planar reflection ([3699d18](https://github.com/Artmann/super/commit/3699d186cc08330e66e99428d26cdfee9224e36c))
* **rendition:** a light limit that counts the surfaces' own light ([#448](https://github.com/Artmann/super/issues/448)) ([4977e7d](https://github.com/Artmann/super/commit/4977e7d4da3bf8a8bcfb9ce94f5a97731b0a33d9))
* **ui:** Canvas.Redraws, and UserData back within the member limit ([#444](https://github.com/Artmann/super/issues/444)) ([3204489](https://github.com/Artmann/super/commit/32044890718442bc87cd9564fe5cf96ebc2259bd))
* **ui:** OnRightClick runs an action on a right press or a held finger ([6afb38f](https://github.com/Artmann/super/commit/6afb38ff249b1196c123c32b932041e83d7558c3))


### Bug Fixes

* **build:** characters in the browser ([30259c2](https://github.com/Artmann/super/commit/30259c2329766db013b4ad8b7f4bc0df39315b92))
* compare cook copy ages in whole days ([#428](https://github.com/Artmann/super/issues/428)) ([f1c8e5a](https://github.com/Artmann/super/commit/f1c8e5a5c4b4ee29f3b15805298d84ce11e69030))
* **cook:** measure metreUvs islands in in-game metres ([2777882](https://github.com/Artmann/super/commit/277788244d903897c13b0308c81f4904352d58c7))
* **examples:** hang the Banners hammock from bar to bar so it doesn't crumple ([4c3615f](https://github.com/Artmann/super/commit/4c3615f4b2a6f5fd91685c6ebf50a56ebea1cf5c))
* **examples:** keep the Banners banner from tangling when balls hit its edge ([a97b6f9](https://github.com/Artmann/super/commit/a97b6f9a38a79d66a3c16d46643d00f8672a3fc6))
* **examples:** peg the Banners towel in one layer so balls can't tangle it ([9356a96](https://github.com/Artmann/super/commit/9356a96acabcdabc9bf283b7af4238565e65dc17))
* **rendering:** steady occlusion history at half and quarter resolution ([c38a346](https://github.com/Artmann/super/commit/c38a346ceb016ffeb389b92394e6166fa1c5458f))


### Performance Improvements

* **rendering:** a switch for a fixed four-tap shadow filter ([#426](https://github.com/Artmann/super/issues/426)) ([f82021d](https://github.com/Artmann/super/commit/f82021d871b8f8d360cfd4c4ea3e13f2443ae720))
* **rendering:** a switch for cheaper ambient occlusion ([#427](https://github.com/Artmann/super/issues/427)) ([2c2c3eb](https://github.com/Artmann/super/commit/2c2c3eb31c1d4744a9007417a1566ea8dbf0bca6))
* **rendering:** build the lighting pass without the parts a frame leaves nothing to do ([#423](https://github.com/Artmann/super/issues/423)) ([bdc032d](https://github.com/Artmann/super/commit/bdc032d213d95c0f82709e5634420cc078baa505))
* **rendering:** compile height maps, wear and puddles out of surface shaders when switched off ([871e1f9](https://github.com/Artmann/super/commit/871e1f9d49430a428fcafa6bdb2868c2a911e5ad))
* **rendering:** compile unused lighting parts out of glass and particles ([cb5962e](https://github.com/Artmann/super/commit/cb5962e412f3cb59c0d1a19f163a96812e6944c5))
* **rendering:** split ao.frag and compile out the bounce and overhead parts ([20e5535](https://github.com/Artmann/super/commit/20e553577b20eb8ee8c27015f529c69a64e14758))
* **user-data:** add Prepare to ready a type's JSON before its first save ([de98bfa](https://github.com/Artmann/super/commit/de98bfacea15fc652232bb2eb3a9bb78f58db9cd))

## [4.0.0](https://github.com/Artmann/super/compare/v3.0.0...v4.0.0) (2026-12-09)


### ⚠ BREAKING CHANGES

* games that rely on Tab focus or interface sounds need the lines above.
* a game that wants them sets input.TabMovesFocus = true and audio.PlaysInterfaceSounds = true.

### Features

* add dynamic meshes that are rewritten in place ([#375](https://github.com/Artmann/super/issues/375)) ([90d4f06](https://github.com/Artmann/super/commit/90d4f06dfdb10363d83fb1d8b24008d1caf7e26c))
* add the Super website with docs, examples and a page to play each one ([f8faa5e](https://github.com/Artmann/super/commit/f8faa5e264b2000c03bf3da22452d50de87e4f20))
* ambient occlusion with a contrast and a strength above 1, and surfaces that take none ([#410](https://github.com/Artmann/super/issues/410)) ([42546e5](https://github.com/Artmann/super/commit/42546e59b97771a8a0c7cc3d43c8e6a5b46ab2a7))
* draw a light's falloff, limit and fade local light, and light a surface at another place ([#393](https://github.com/Artmann/super/issues/393)) ([c171241](https://github.com/Artmann/super/commit/c171241bccbe442304ea9c49a12d2ba6116c5e25))
* draw a range of placings, allow 128 compute dispatches a frame ([#374](https://github.com/Artmann/super/issues/374)) ([aa28f40](https://github.com/Artmann/super/commit/aa28f40bd80462f39a6223b65c30fd31a925e0a8))
* draw models where compute shaders placed them ([d85d179](https://github.com/Artmann/super/commit/d85d179341e00f68342d0a52e2b8aa30f969d089))
* exclusive fullscreen, a title bar for windowed mode, and a themed title bar ([#382](https://github.com/Artmann/super/issues/382)) ([cabfacb](https://github.com/Artmann/super/commit/cabfacb3d88e5c165da6a3edc2c5da2577d248c3))
* fetch content from sources as a game needs it ([e1b6dbf](https://github.com/Artmann/super/commit/e1b6dbfa6dc6435cd21b8e34cc77f48f632ab8bd))
* Hoverable, a view that stays hovered over the buttons inside it ([#384](https://github.com/Artmann/super/issues/384)) ([e9015b7](https://github.com/Artmann/super/commit/e9015b7e7d12c549b6e4ed9994cdf4acb59eba42))
* let a game draw its own hold button ([#404](https://github.com/Artmann/super/issues/404)) ([edb0b95](https://github.com/Artmann/super/commit/edb0b959936709b9455645093cfe7dd094af6acc))
* let a game hold a shader's vertex part still, so lights keep its shadows ([#412](https://github.com/Artmann/super/issues/412)) ([5aa9aeb](https://github.com/Artmann/super/commit/5aa9aebc6d4998e85136bba31e53ec5811f4b3dc))
* let a game set its interface scale while it runs ([#398](https://github.com/Artmann/super/issues/398)) ([cfeada3](https://github.com/Artmann/super/commit/cfeada30a4a16f047c7787fd01ac080e594050af))
* let a key hold a hold button ([#407](https://github.com/Artmann/super/issues/407)) ([2a9b47a](https://github.com/Artmann/super/commit/2a9b47acaa007fa4224a2d5d6e943dfda2caefff))
* let a scroll view be given its offset ([#396](https://github.com/Artmann/super/issues/396)) ([19634b8](https://github.com/Artmann/super/commit/19634b8dca59c8293736778682613f16f65fff07))
* let a surface cast no shadow at all ([#397](https://github.com/Artmann/super/issues/397)) ([f3662c8](https://github.com/Artmann/super/commit/f3662c8eee7f685b34e7e5722fed72014bd630f2))
* let a surface shader move its vertices ([#381](https://github.com/Artmann/super/issues/381)) ([9257046](https://github.com/Artmann/super/commit/92570464092c404d6ceb1a5fb38ac42e27ae0cd8))
* let a surface shader take a share of the daylight and of the suns' shadows ([#413](https://github.com/Artmann/super/issues/413)) ([ddad607](https://github.com/Artmann/super/commit/ddad607c5ea0dc299ec28512aabe57ebd63a6816))
* let a text field share its keys with the game, and put the caret after text the game puts in ([#392](https://github.com/Artmann/super/issues/392)) ([b4c9c15](https://github.com/Artmann/super/commit/b4c9c15b0bfa0f47f554f278fc6b7a127ec09140))
* let a theme style the scroll bar ([#383](https://github.com/Artmann/super/issues/383)) ([807a393](https://github.com/Artmann/super/commit/807a39375db34efc4cedb900befd7df3eff86a71))
* let a theme style the text caret ([#391](https://github.com/Artmann/super/issues/391)) ([d8edc58](https://github.com/Artmann/super/commit/d8edc58526a22c5ee058e7e39c446a9bbe99a449))
* let a tooltip set how long the cursor rests before it shows ([1176333](https://github.com/Artmann/super/commit/1176333b8c0b1f427d284387d66d881082bdbe59))
* let a view set how far the wheel scrolls ([#401](https://github.com/Artmann/super/issues/401)) ([f4e9209](https://github.com/Artmann/super/commit/f4e92097ac5e8b1ecc5064664560a901da33b442))
* let a view turn the sun's shadows off, and make a hard sun's shadows cheaper ([#402](https://github.com/Artmann/super/issues/402)) ([0f1f0b9](https://github.com/Artmann/super/commit/0f1f0b9e9a3b28b83208f37c4f446e73f59c7a11))
* let a view write its body as a Build method ([#405](https://github.com/Artmann/super/issues/405)) ([3daa234](https://github.com/Artmann/super/commit/3daa2340d73b618b9899af4b1140bb5901c732ed))
* let ambient occlusion darken lights that cast shadows ([#403](https://github.com/Artmann/super/issues/403)) ([b780bcb](https://github.com/Artmann/super/commit/b780bcb9781227cd6c85c8489d1bbf4496c3250f))
* let Audio.Play set an exact pitch ([#362](https://github.com/Artmann/super/issues/362)) ([37a07d6](https://github.com/Artmann/super/commit/37a07d6d1cb3145b9f427bc712627fc05441e314))
* let compute shaders bind textures by name, capture the lit scene from above, and let a surface add light of its own ([#395](https://github.com/Artmann/super/issues/395)) ([f9fb043](https://github.com/Artmann/super/commit/f9fb043ba48535d34f3582927862c63ee9ef317a))
* let custom transparent shaders read a planar capture of reflection sources ([#354](https://github.com/Artmann/super/issues/354)) ([12978e2](https://github.com/Artmann/super/commit/12978e278d7192b0e0d4db18d98c74b9c33d4385))
* let generated meshes carry per-vertex channels for surface shaders ([#347](https://github.com/Artmann/super/issues/347)) ([dc80372](https://github.com/Artmann/super/commit/dc8037297213abccccbbe4d70e128a6ce659a6ea))
* let orthographic cameras set how far their depth reaches ([#351](https://github.com/Artmann/super/issues/351)) ([04586f4](https://github.com/Artmann/super/commit/04586f43ac274bea3240753dcb7b5a53da223804))
* let surface shaders read a storage buffer, and transparent ones move their vertices ([#400](https://github.com/Artmann/super/issues/400)) ([dad8a95](https://github.com/Artmann/super/commit/dad8a955b97e1708e0ba3d11e5b6f5bc4fc311da))
* let the mouse drag a scroll view that pans ([#399](https://github.com/Artmann/super/issues/399)) ([fcc5fbe](https://github.com/Artmann/super/commit/fcc5fbe966f3cf0b454a548b62b7b4a5878f336c))
* list the monitors and their sizes, and choose which one the window is on ([#380](https://github.com/Artmann/super/issues/380)) ([0aa4b18](https://github.com/Artmann/super/commit/0aa4b18477412913927a93008da2a525de529761))
* make Tab focus and interface sounds opt-in ([#357](https://github.com/Artmann/super/issues/357)) ([a657f92](https://github.com/Artmann/super/commit/a657f92059e7ba5623dd94b189ef24bffff74a0a))
* mount bundles of cooked content while a game runs ([d296623](https://github.com/Artmann/super/commit/d296623f7267a1bee0f0ab9810e45ad246c2a22b))
* open the game inside another program's window with --parent-window ([#366](https://github.com/Artmann/super/issues/366)) ([fcb4e07](https://github.com/Artmann/super/commit/fcb4e076fbceef28d196fdc0e21a083a3d05dc41))
* pitch and pitch variation on looping Sound entities ([#367](https://github.com/Artmann/super/issues/367)) ([91a15f8](https://github.com/Artmann/super/commit/91a15f81d17e0c26c39d80dbcbf5a7e7dfeac6a3))
* publish the website's games in CI and upload them to R2 ([2cf7b26](https://github.com/Artmann/super/commit/2cf7b26067a52758712691bb1b1e12127f16577a))
* put the CC0 and CC BY example assets in git ([85ee951](https://github.com/Artmann/super/commit/85ee951bca389d7493d471d4e2ce08339b9d6c83))
* read game state in the interface through selectors ([#387](https://github.com/Artmann/super/issues/387)) ([8db6fc1](https://github.com/Artmann/super/commit/8db6fc11b2d8dff7f71c6f5ede8bbaed7247e2a4))
* read pictures and sounds from files while the game runs ([#363](https://github.com/Artmann/super/issues/363)) ([1fdb0f1](https://github.com/Artmann/super/commit/1fdb0f1c43bf3430ed6c227ce8f1d2eed0e0c986))
* show a background colour behind the scene while a sky still lights it ([#353](https://github.com/Artmann/super/issues/353)) ([3cabc90](https://github.com/Artmann/super/commit/3cabc90300ebef63afc1b0f51129d61b2dfbc4e2))
* show a GitHub icon in the header in place of the GitHub and Get started links ([f187490](https://github.com/Artmann/super/commit/f187490766a6440c66c96aedd10393cf7b3bb729))
* storage buffers for game compute shaders, with read-back ([#370](https://github.com/Artmann/super/issues/370)) ([a9597fb](https://github.com/Artmann/super/commit/a9597fbda3c60baa400fcc927afc3d7eb45e8a6d))
* work out ambient occlusion at a quarter of the screen's size, and average it without copying its history ([#409](https://github.com/Artmann/super/issues/409)) ([f367d0e](https://github.com/Artmann/super/commit/f367d0e3a16ee0044fa83d3bc877a93bdade464a))


### Bug Fixes

* bound the size of pictures and sounds read from files ([#364](https://github.com/Artmann/super/issues/364)) ([3ee6dcc](https://github.com/Artmann/super/commit/3ee6dccddb711587f69ab96ee65358516f75b09a))
* cook bundles into bundles/&lt;name&gt; away from Windows, not a folder named with a backslash ([bc8e28e](https://github.com/Artmann/super/commit/bc8e28e099bf4f3b5d367bac6889c7092fcc46ed))
* decode overlay, line and grid colours with the exact sRGB curve ([#361](https://github.com/Artmann/super/issues/361)) ([7a16112](https://github.com/Artmann/super/commit/7a16112136ed60527afaf6d3f772731868df8d91))
* draw a model that hasn't arrived yet with a part mask as nothing ([c0714e3](https://github.com/Artmann/super/commit/c0714e3b3236ee441609a330555a817b96daf6e8))
* end a content fetch on the first tick after its objects arrive ([#408](https://github.com/Artmann/super/issues/408)) ([5985af3](https://github.com/Artmann/super/commit/5985af37796d8c50257c73c752db2ecaf9ed2698))
* find ambient occlusion along an orthographic view's rays, and keep the direct share at any shadow strength ([#406](https://github.com/Artmann/super/issues/406)) ([676c9e5](https://github.com/Artmann/super/commit/676c9e5aa420aa0e89828c75490c038da14d21d6))
* hand the old swapchain to the new one, so switching vsync or resizing stalls less ([#394](https://github.com/Artmann/super/issues/394)) ([5bd3d01](https://github.com/Artmann/super/commit/5bd3d011eabdee3c405df83897876bbd58e54b90))
* hide the window as soon as the player closes it ([#365](https://github.com/Artmann/super/issues/365)) ([1f0982b](https://github.com/Artmann/super/commit/1f0982bc818224b0a6b283a9d5d504daaa538add))
* keep compute dispatches from a scripted shot's rendered ticks ([#373](https://github.com/Artmann/super/issues/373)) ([c52be61](https://github.com/Artmann/super/commit/c52be61151fcd33ab679921797ab1b09b5903b65))
* keep moving casters' shadows right after a reload, a failed shader and in the probes ([#385](https://github.com/Artmann/super/issues/385)) ([e6835a5](https://github.com/Artmann/super/commit/e6835a53f9d44fb29962026d62f8fcf2a94a0a73))
* let a game from the Super package run in a browser ([65edc48](https://github.com/Artmann/super/commit/65edc481841e3c3dd283a8e36c0621044eff0072))
* let super-cook run from a copy so parallel builds do not lock it ([#372](https://github.com/Artmann/super/issues/372)) ([0200ee3](https://github.com/Artmann/super/commit/0200ee31b17c1d7858959db5ea2a5d04267755f7))
* let the placed copies kernel convert to WGSL ([57792e8](https://github.com/Artmann/super/commit/57792e8cc952f089fe56a0b41b4b7bb04013270d))
* line up the docs tabs with the header ([13c9b38](https://github.com/Artmann/super/commit/13c9b38041e5ab5fc1739831eadad328136d78c5))
* publish only the content objects the manifest names ([d433b0e](https://github.com/Artmann/super/commit/d433b0e53ce1917845a1c0f78b5fc6930ce20af7))
* rewrite links inside docs tables, make the install copy button an icon and give the play sidebar room ([26d42a2](https://github.com/Artmann/super/commit/26d42a2b347ce80337b9253eb8a20d4411548f65))
* serve the static export with npm start ([c648a99](https://github.com/Artmann/super/commit/c648a9972e5792a592f183802ff3b62ae554cc94))


### Performance Improvements

* grow the frame's draw lists by doubling so a growing scene doesn't remake them each frame ([#377](https://github.com/Artmann/super/issues/377)) ([24438b0](https://github.com/Artmann/super/commit/24438b07bc1a4a8890a593f7c5d0b2daf8837a07))
* keep the Vulkan pipeline cache between runs ([#368](https://github.com/Artmann/super/issues/368)) ([5ac4c4b](https://github.com/Artmann/super/commit/5ac4c4b4a5602a296a8508c60dd2dd47fde6bf1a))
* reuse the shadow tile cache's hasher so checking tiles allocates nothing ([#376](https://github.com/Artmann/super/issues/376)) ([fd4b5ae](https://github.com/Artmann/super/commit/fd4b5ae77987059727010a8750efa7ead1e1abf7))
* set up the gamepad while the renderer starts ([#369](https://github.com/Artmann/super/issues/369)) ([dfb2ab9](https://github.com/Artmann/super/commit/dfb2ab99dd74fadbc3c5eb04f9fe3aa41af83a18))
* update the interface without garbage ([#389](https://github.com/Artmann/super/issues/389)) ([9759927](https://github.com/Artmann/super/commit/975992743a1192397e1bcbb87ca7d6496d8e8120))

## [3.0.0](https://github.com/Artmann/super/compare/v2.2.0...v3.0.0) (2026-12-04)


### ⚠ BREAKING CHANGES

* draw to a renderer surface instead of a Vulkan one

### Features

* a command that publishes every example for the browser and serves a gallery that plays them ([02a6161](https://github.com/Artmann/super/commit/02a61618cb3b3de2dbc1f4303ccb129f7b4449ab))
* a jumper buffers an early press and can fall faster than it rises ([4cf6c83](https://github.com/Artmann/super/commit/4cf6c838014421a61055e2c3a485dc669d65d544))
* a palette of named colours for code, material graphs and model rules ([ef575a1](https://github.com/Artmann/super/commit/ef575a16666bbbbfd512629e9d1c28d5039ac646))
* a pressable that focus passes over ([b21240a](https://github.com/Artmann/super/commit/b21240a2d9c22ea40210bcd32084f6038dff5bfd))
* add a UI drawing canvas ([#306](https://github.com/Artmann/super/issues/306)) ([9386b2f](https://github.com/Artmann/super/commit/9386b2fc135fcc374fe722b228e51fedf25c5305))
* add GPU layer ids and command list ([21e13c5](https://github.com/Artmann/super/commit/21e13c5224de2a976cbaa97357afc2fd919835f8))
* add height-field colliders built from terrain chunks ([3ac58c8](https://github.com/Artmann/super/commit/3ac58c8a1c1fd9b4f8763926720e6d7f50d67602))
* add saved games kept as JSON slots ([c72e230](https://github.com/Artmann/super/commit/c72e230140fcf7805c49ed9c2cc2170c35de5d2c))
* add sun shadow strength control ([89b72a8](https://github.com/Artmann/super/commit/89b72a879bb245ebc88cfaaf075227b66c2ca2e4))
* add the GPU layer device with a Vulkan backend ([76f430f](https://github.com/Artmann/super/commit/76f430f8ef06e1fcd0f3a23e7caaa887def23cd5))
* allow configuring the view background ([646c0c0](https://github.com/Artmann/super/commit/646c0c0302de137824c54858c29470bb96229847))
* ask for a click when the game is in a frame, and report the time to the first frame ([8707933](https://github.com/Artmann/super/commit/87079337c532d9c71f91706355c8aafc38d57d70))
* build the lighting pass for the web ([#279](https://github.com/Artmann/super/issues/279)) ([68f07b5](https://github.com/Artmann/super/commit/68f07b50f1db2b719c4f5426cba8f851ee0babe5))
* build the material passes for the web with one material's textures a group ([61e1e65](https://github.com/Artmann/super/commit/61e1e65e6db12f58c209dd6fdeabb3a73b92cd3f))
* change window mode and size during play ([#307](https://github.com/Artmann/super/issues/307)) ([176b9f0](https://github.com/Artmann/super/commit/176b9f011550e561bb24a0dfa48c5bd75ca904a9))
* check every web example in a headless Chrome ([9b3ed05](https://github.com/Artmann/super/commit/9b3ed05f1ecbbe4ea236cf490378d421460a9106))
* draw Courtyard in the browser ([43d2c99](https://github.com/Artmann/super/commit/43d2c99062360f489bf6e4f9b36a086a72bfc8a9))
* draw custom transparent surface shaders ([#316](https://github.com/Artmann/super/issues/316)) ([fd4bf38](https://github.com/Artmann/super/commit/fd4bf383cb1bcaea790e48fa386fd10d4e86d4dc))
* draw material textures in the browser ([74cc721](https://github.com/Artmann/super/commit/74cc721dda0f14ea76d50d9f3da3c56376d7b9d6))
* draw meshes through the GPU layer ([4b30d22](https://github.com/Artmann/super/commit/4b30d22107b76edbbd0fb4cf3e8fa8463b0a8f0a))
* draw pixel fonts with hard edges ([#308](https://github.com/Artmann/super/issues/308)) ([bedf6e4](https://github.com/Artmann/super/commit/bedf6e458b2dae72283b1986557cd28f64f7de3f))
* draw Shapes in the browser ([4316c85](https://github.com/Artmann/super/commit/4316c853eb684d673840c921f4df2c20942ebebe))
* draw textured particles and flipbooks ([#315](https://github.com/Artmann/super/issues/315)) ([f49609b](https://github.com/Artmann/super/commit/f49609b166158acc48a3498a25c3e708dfcd15bb))
* draw through WebGPU in the browser ([d9e2178](https://github.com/Artmann/super/commit/d9e21786f8add2a56ff7ba2cbedfc4109f42c89e))
* draw to a renderer surface instead of a Vulkan one ([dbda841](https://github.com/Artmann/super/commit/dbda84107ab83e72990919b0017ab712eaf51ff3))
* edit multiple lines in text fields ([#313](https://github.com/Artmann/super/issues/313)) ([13cfcb4](https://github.com/Artmann/super/commit/13cfcb408814bf0c45db8c18c23c296839012c15))
* expose reflection sources to transparent shaders ([#336](https://github.com/Artmann/super/issues/336)) ([8f0a8ea](https://github.com/Artmann/super/commit/8f0a8ea2c03a907371cd4592e1ba4f82255de025))
* feed DOM input into the game's input ([2eabb1c](https://github.com/Artmann/super/commit/2eabb1c0c37c36498eebbb3bd93729e32e91c9b4))
* give each material its own bind group in the browser ([ca2473a](https://github.com/Artmann/super/commit/ca2473a77594435489776713c8b924fbaf6fadfb))
* keep user data in the browser's storage, and lock the pointer and go full screen on the page ([7a265ca](https://github.com/Artmann/super/commit/7a265ca05262a707da57ff8eaf4d56ec47759d81))
* let a game ask for high GPU priority ([#343](https://github.com/Artmann/super/issues/343)) ([07521f1](https://github.com/Artmann/super/commit/07521f16d64c1f3b8a0fde4cc4770cd9e43e0379))
* let a model show only part of itself with an opacity ([#345](https://github.com/Artmann/super/issues/345)) ([9bfed91](https://github.com/Artmann/super/commit/9bfed9166a2e0d0409f7bcc21391848a5c2dc0f1))
* let a pipeline take more constants than its shaders read ([e4bac93](https://github.com/Artmann/super/commit/e4bac938ff2839cc013f97cd468af19ef3d1c9b1))
* let a window without focus draw nothing ([#217](https://github.com/Artmann/super/issues/217)) ([df92da7](https://github.com/Artmann/super/commit/df92da761d62ef41811dda5d24710d56c6410b7c))
* make fragment shaders from compiled code through the GPU layer ([761d068](https://github.com/Artmann/super/commit/761d068b8ecb0d70cb68ebd58be5f0560fe9ac38))
* make the scene pipelines through the GPU layer ([0884985](https://github.com/Artmann/super/commit/08849856942d8d6dc8b7c9cbf427dfc860440505))
* make the window's format a GpuFormat ([08b6191](https://github.com/Artmann/super/commit/08b619113aed38638ca1b2388a725af9b480e5da))
* mark the GPU timer on the frame's command list ([1acea42](https://github.com/Artmann/super/commit/1acea4274e1055aab4e6bdea625df2d7f1185de6))
* material rules a folder's cook.json shares with the models below it ([8e0e123](https://github.com/Artmann/super/commit/8e0e1232800280fe0ab430454b2a847c25cb2d75))
* metre UVs for a quick unwrap, scaled island by island ([ee1abc3](https://github.com/Artmann/super/commit/ee1abc3c1ca13a9bd6d3b680f9952e7e2e13eb2a))
* pan and zoom interface content ([#309](https://github.com/Artmann/super/issues/309)) ([6d0c2f2](https://github.com/Artmann/super/commit/6d0c2f2f50de7e481dfd66a4678f604598fc2fc8))
* play a game a frame at a time for the browser ([36dd402](https://github.com/Artmann/super/commit/36dd4029fded685831170aaa511a903c467e30a6))
* play sound in the browser through an AudioWorklet ([32a7cfa](https://github.com/Artmann/super/commit/32a7cfafea3c0f8001bfdf70092cf6b3e2c84dfa))
* preserve exact scene colours ([#304](https://github.com/Artmann/super/issues/304)) ([261a274](https://github.com/Artmann/super/commit/261a2749047041f1b598f8193f04abfa38e61e62))
* publish a game for the browser ([686a260](https://github.com/Artmann/super/commit/686a260b99a10d8e468b6c5bbe67d1a8e2067530))
* record the anti-aliasing and upscaler inputs on the frame's command list ([26b58b3](https://github.com/Artmann/super/commit/26b58b370ec4e8126a73e5301e9643ed3c6a5cc1))
* record the frame on the GPU layer's command list ([20aea23](https://github.com/Artmann/super/commit/20aea23029d8fc3dad95899b575830356cd01708))
* record the G-buffer, decals, glass and particles on the frame's command list ([3abfbd0](https://github.com/Artmann/super/commit/3abfbd0446908a8b264258358f81d2672ecaeb74))
* record the light probes and reflection capture on the frame's command list ([28d9add](https://github.com/Artmann/super/commit/28d9add674cd999c0864be4e7045b27bf649d8ae))
* record the planar reflection, clouds and fog on the frame's command list ([bd1ce30](https://github.com/Artmann/super/commit/bd1ce3029a0a840fb4d4081f43f6a132fba6a3f1))
* record the post passes on the frame's command list ([94edb19](https://github.com/Artmann/super/commit/94edb197b2f74788971ca1034eeac2c6f6908c90))
* record the shadows, grass and light clusters on the frame's command list ([2d6ca1f](https://github.com/Artmann/super/commit/2d6ca1f5b2736dadf150eee403e1f14cc2f34253))
* record the sky's redraws on the frame's command list ([efd8f99](https://github.com/Artmann/super/commit/efd8f993dab11d41eb524f30a5a8f03fa4d4df95))
* run compute passes through the GPU layer ([e5ab940](https://github.com/Artmann/super/commit/e5ab940068ce30f47875df25ea3fd58e2925a26c))
* run physics in the browser by linking Jolt into the page ([e60fcb6](https://github.com/Artmann/super/commit/e60fcb66e797e5d89fe8c759b193a4b2dccdb04d))
* share values and textures across surface shaders ([#312](https://github.com/Artmann/super/issues/312)) ([0cb5c47](https://github.com/Artmann/super/commit/0cb5c47ea8ebc8a7ced2e5fb156b782d9ae15d4b))
* start a game in the browser from Game.Run ([aac538b](https://github.com/Artmann/super/commit/aac538bb359dfc6522fd2e822eeca32e2c49c2d5))
* support nearest filtering for pixel art ([#314](https://github.com/Artmann/super/issues/314)) ([8356318](https://github.com/Artmann/super/commit/83563182bf03b9028afb3ef9ce9c82c6d6068ef3))
* support sheared orthographic cameras ([#305](https://github.com/Artmann/super/issues/305)) ([ce0def0](https://github.com/Artmann/super/commit/ce0def0d740ee1d82d6bb6c0eb58b4c42a56105a))
* write binding layouts for compiled shaders ([3233b59](https://github.com/Artmann/super/commit/3233b594064aa03c4056a78bb607eecff44e876e))


### Bug Fixes

* build only Jolt's libraries for the browser, so CI's Windows runner can link them ([e22f937](https://github.com/Artmann/super/commit/e22f9370c6df4edddc1c5738bf82c123c881276f))
* call Jolt's shape overlap with the callback as a pointer, so overlaps work in the browser ([359d2fa](https://github.com/Artmann/super/commit/359d2fa5a7c447d5ff41945273a2f5323cbf8fd0))
* check material groups without allocating, and list the web's toon and clamp limits ([0c05373](https://github.com/Artmann/super/commit/0c05373511d9d4240986d184d28466b228ec1ef5))
* cook into the normalised output folder so the skip finds it on macOS ([a1af9e7](https://github.com/Artmann/super/commit/a1af9e70c23bf7a66014f2e6358f58d3c4a3803c))
* cook models again since the tangent repair ([4d1bb7d](https://github.com/Artmann/super/commit/4d1bb7d112cef646bbdcaac89449ea31f2141a9c))
* drop a released bake page's placement and narrow the write barriers ([5904b77](https://github.com/Artmann/super/commit/5904b77b8bfa2311c045bb0e1ae0b1815c60361a))
* drop the unused EndBlendOnto and say how mip draws weigh odd sizes ([fb973f3](https://github.com/Artmann/super/commit/fb973f32e1ee61193a407424e73636ef3eafbdc5))
* fill a new overlay atlas on the next frame instead of flushing at once ([f6db26b](https://github.com/Artmann/super/commit/f6db26b1a547b27205886eed264613003ce8f806))
* fill the mipmapped sampler test's cube by drawing, as it is no longer a transfer target ([e321e39](https://github.com/Artmann/super/commit/e321e397090d7f8af043cb4375f0243b26e8d731))
* flush saves to disk before moving them into place ([51b9689](https://github.com/Artmann/super/commit/51b9689905288e12344b76be792ac840909150d5))
* give every web shader binding its own number ([2dae707](https://github.com/Artmann/super/commit/2dae707f1dc7351f7e33583dfcdee3600838f46d))
* give static draws the same bake ids in the browser ([9001a93](https://github.com/Artmann/super/commit/9001a93cd4bd6b3f116d03bda9e7b98c0e04c46e))
* keep a capture the game asked for when a waited capture throws ([f489d1c](https://github.com/Artmann/super/commit/f489d1cd89649ed9cefe1deda3deeea60daa1079))
* keep every mouse button, Ctrl and window-only arguments in the browser ([aeab97a](https://github.com/Artmann/super/commit/aeab97a3ac78d969d9840a78c764b2a34505e787))
* keep grid overlays still under anti-aliasing ([be47be5](https://github.com/Artmann/super/commit/be47be55ee9d6b2e2c1d7ab7a64116ff1bf80274))
* keep the browser loading bar moving forward and show Starting before Load ([f553ffe](https://github.com/Artmann/super/commit/f553ffe8aeb54b58a745a9b951619a99569f3342))
* keep the game's frame limits under a --graphics preset ([#219](https://github.com/Artmann/super/issues/219)) ([d57ae74](https://github.com/Artmann/super/commit/d57ae74bd60e6552c26cb926854d7ebbf27be7f9))
* leave buffer ids and vertex and index buffer commands to the pass that first uses them ([9db1e4d](https://github.com/Artmann/super/commit/9db1e4d606a548ea48c0913cf5b96820c9adafdf))
* let the before-and-after formatter run on Windows ([8f7b7ab](https://github.com/Artmann/super/commit/8f7b7ab882f8f133089ec5ab51fbb5398d6e8e70))
* lock the cursor only while the game's window is in front ([9531b11](https://github.com/Artmann/super/commit/9531b11ca04df6ff3481e61d36b8703cb448ea0b))
* make FSR's targets when it starts on the same frame the swapchain is made again ([c9ce304](https://github.com/Artmann/super/commit/c9ce304de363c3ef413da8172adf5192ea63491c))
* make the gallery mirror tests pass on macOS and when files share a timestamp ([7862687](https://github.com/Artmann/super/commit/7862687d5c39e4cefc24c8dc7f187d33d4c7341d))
* order overlapping buffer writes and wait for earlier GPU writes ([e92bcb0](https://github.com/Artmann/super/commit/e92bcb092cdffeb6e90f43d62920a384c9e5038b))
* publish games that spawn with a list of components for the browser ([059cdb4](https://github.com/Artmann/super/commit/059cdb4b57ec460d62cc2fa6c75d82a10896abe2))
* re-adopt Ldr when its image changes and wait on compute before loading a target ([cc349d8](https://github.com/Artmann/super/commit/cc349d84ad6c01a5229a9b29229f74aaac4dc021))
* refuse height-field triggers ([bf2fbe0](https://github.com/Artmann/super/commit/bf2fbe0c84046492e345759e7643e74e7dcbf8d5))
* remake reflection blur groups after the cubes grow, and stop the fog allocating each frame ([4ff2507](https://github.com/Artmann/super/commit/4ff25078c7218757057f0fd9826f06e9d7bbb4b7))
* scale block-compressed textures to whole blocks so WebGPU draws them ([79ae89c](https://github.com/Artmann/super/commit/79ae89ca859d0dbf72cdde1867301d87eba06af7))
* skip a timed frame that left a mark out and test the tick period ([1a283b7](https://github.com/Artmann/super/commit/1a283b7a89b8cfd659bbbef75945d9f8ca8ec9da))
* stop dotnet runs waiting 15 minutes on idle MSBuild nodes ([5f9e333](https://github.com/Artmann/super/commit/5f9e3333d93e63f6c568a31e8c0e77914b400908))
* take out triangles with no area before tangents, so a Mac cooks the same models ([c7f22e8](https://github.com/Artmann/super/commit/c7f22e824439802d945fb8dbdd68118673b7068c))
* test indirect draws at an offset and correct the grass profiling note ([bbcd08d](https://github.com/Artmann/super/commit/bbcd08d12e209ee91afc652580bafef18c20fd1b))
* unpack light bakes in the browser ([6ba083f](https://github.com/Artmann/super/commit/6ba083fbb23a9e4b1b50e7aa93f8598711e059ee))


### Performance Improvements

* compile shaders side by side instead of one at a time ([1274bce](https://github.com/Artmann/super/commit/1274bceb4071ae0282cd88dedf9db19bf33b281e))
* cut the browser freeze after loading by speeding up lightmap unwraps and terrain chunks ([d241706](https://github.com/Artmann/super/commit/d241706870112796a3924aeb998350db40f3a831))
* drop ICU, the symbol map and Vulkan from browser builds, shrinking the download by a third ([9467f7d](https://github.com/Artmann/super/commit/9467f7d867dd6e98d37d9068c6be3a4cd374d2e9))
* fold the light probes side by side and keep the browser's GPU queue short ([98a7abc](https://github.com/Artmann/super/commit/98a7abccedc96b22d79e8245a57366f0969c45a7))
* give Reef an eighth of its fish in the browser ([7f7c909](https://github.com/Artmann/super/commit/7f7c9091e00514e112fc31231b7a538a2f5e8938))
* keep the nested browser publish from building the engine libraries again ([f236658](https://github.com/Artmann/super/commit/f23665860b6780c421f078538af66a104ad38f27))
* measure only the interface views that changed ([ad05b3b](https://github.com/Artmann/super/commit/ad05b3bd47bf000013a1376097c577f6d6793668))
* publish every example in one build, and take only the pictures whose page changed ([485771c](https://github.com/Artmann/super/commit/485771cb3286200740667116b9875322b6c23e02))
* publish the web gallery in seconds ([bb46af2](https://github.com/Artmann/super/commit/bb46af20d5229bbd6349042b5691b4e5e97047fd))
* restore the gallery as one graph, link pages into it, and take pictures without validation ([92d6942](https://github.com/Artmann/super/commit/92d694257a18d0450bff46d6c856beb2cc3d3272))
* skip the SDK install and workload manifest update in the browser job ([0b50e84](https://github.com/Artmann/super/commit/0b50e84ecba2ce6fe5b232349ecde6f38469f0f6))
* speed up Reef in the browser ([0b6eb2a](https://github.com/Artmann/super/commit/0b6eb2a49b93d0a42976bef8a4644e71487cc12e))
* swap the overlay atlas without waiting for the GPU ([c65ed64](https://github.com/Artmann/super/commit/c65ed6455614daff00432ed68977c3061b32ae29))
* trim every gallery example in one shared ILLink run ([da2fe04](https://github.com/Artmann/super/commit/da2fe0401c86e0c8e72c1bc6fb66e9458cf2b749))

## [2.2.0](https://github.com/Artmann/super/compare/v2.1.0...v2.2.0) (2026-11-27)


### Features

* art panels ([1e2a4e3](https://github.com/Artmann/super/commit/1e2a4e3d87d06b98021ccbe5fd3c4c506fe6ad0d))
* auto exposure limits, a slower speed into the dark and centre-weighted metering ([385eac9](https://github.com/Artmann/super/commit/385eac9e5e86981e8c9f7493b0b573b6dede13ba)), closes [#20](https://github.com/Artmann/super/issues/20)
* debug drawing in the world: lines, shapes and labels in channels ([#185](https://github.com/Artmann/super/issues/185)) ([2cdf67c](https://github.com/Artmann/super/commit/2cdf67c87fb0eb1e13760e70d36e26572f9d0f2c))
* device prompts ([d238dee](https://github.com/Artmann/super/commit/d238dee96636c96183604c3d0e121e743232404e))
* Doppler effect for moving sounds ([f2a5189](https://github.com/Artmann/super/commit/f2a51896757d55ea5d265db31e4588ad053dcd43))
* duck music and ambience under dialogue, and channels under each other ([395eedc](https://github.com/Artmann/super/commit/395eedca0120bc163db8373d3c4b969c24b346ee))
* game controls ([266301b](https://github.com/Artmann/super/commit/266301b304e1a99b54f0c6fbe0ee0b235fe242c3))
* game focus ([de17a3c](https://github.com/Artmann/super/commit/de17a3cc3ccf6a3e4fd42cc72b2d9344e4d2c28f))
* grid debug overlays for outlines, coordinates, heat maps and highlighted cells, with the Plots example ([886e7d9](https://github.com/Artmann/super/commit/886e7d9cf8f4c5e402646c6cd75bb4f74eb95030))
* grid footprints, maps, named grids, floors, offsets, mirroring and flood fills ([ae1c983](https://github.com/Artmann/super/commit/ae1c983e30e84c2ef25b6dc7ad38bfb395baa25c))
* grid overlays for the player, laid on the ground with lines, fills and a focus round the mouse ([2bd3852](https://github.com/Artmann/super/commit/2bd385213a84dac779e93925b3e5cee609ff707d))
* interface sounds ([6690712](https://github.com/Artmann/super/commit/6690712854d34f15300b1e69f3154bac7f1780f3))
* interface text in a game's own fonts, cooked from .ttf and .otf ([2b2a5f9](https://github.com/Artmann/super/commit/2b2a5f9cc04ab41af06c8a58cc6bc2989af6fdd5))
* motion ([f672668](https://github.com/Artmann/super/commit/f672668bb791038120229520da9c7fc97419832c))
* popups for the interface: menus, context menus, a menu picker, alerts, confirmation dialogs, sheets, popovers and toasts ([6cf1a86](https://github.com/Artmann/super/commit/6cf1a86ceeeaece358fb2d9c704f7c95c88b5964))
* root motion that carries turns from the clips named as turning ([c63a353](https://github.com/Artmann/super/commit/c63a353627ac3e14bb917d448e3ceac61ec57836))
* showcases ([9ba2941](https://github.com/Artmann/super/commit/9ba29416a348d33c83cdb8247ff0be338e14204e))
* square and hex grids with picking, neighbours, lines, ranges, rings and turning ([2899d6a](https://github.com/Artmann/super/commit/2899d6ae88ea7fabc698581f2ac86f8f0411c452))
* story and screens ([b0cb887](https://github.com/Artmann/super/commit/b0cb8877dcb35ac7c84d171a96da7b2fcd442af8))
* tell the game when its window loses focus ([e2c5e83](https://github.com/Artmann/super/commit/e2c5e833e1339fe4d0c21c93e1a84148748c5353))
* tile maps of modular pieces that fit their neighbours, loaded from JSON levels, with the Tiles example ([26cfa69](https://github.com/Artmann/super/commit/26cfa693ccef6d596296357d30992eb1f3e2b6f6))
* touch for the interface: taps, drags that scroll and fling, long presses, and fingers for the game ([403f283](https://github.com/Artmann/super/commit/403f283a0f849980abeb41f3f1460ae0bee338d3))
* UI animation and showcase screens ([828e986](https://github.com/Artmann/super/commit/828e986227433ad959b0c5f48ca378d32d354b97))
* UI containers: cards, labelled content, forms and sections, disclosure groups, tab views and navigation stacks ([da0e9c7](https://github.com/Artmann/super/commit/da0e9c72726038298bf2befaf4e6e12ae27e8d23))
* UI controls: button styles, toggles, sliders, steppers, pickers, progress, gauges and semantics for tests ([8a5c8a4](https://github.com/Artmann/super/commit/8a5c8a462e9cfa6dc0f1655cdea256161126b2d8))
* UI focus with the keyboard and gamepad, and text fields ([8630455](https://github.com/Artmann/super/commit/8630455fb33108c8d9a3247312640ae09f6fef6d))
* UI foundations: themes, text styles, gradients, shadows, shapes, icons, badges, labels, key hints and the Storybook example ([ee03e7d](https://github.com/Artmann/super/commit/ee03e7d7e5a6a5b5d195a1f0e8814a88b6d53fbb))
* UI layout: overlays, view backgrounds, offsets, hiding, layout priority, aspect ratios, grids of rows, flow stacks, views that fit and lazy stacks ([4333927](https://github.com/Artmann/super/commit/4333927c875f57aeda48f66229ce2ab28fadbfac))
* world on screen ([07418ab](https://github.com/Artmann/super/commit/07418ab2f408d4d3d13cfad809b08e988af94600))


### Bug Fixes

* reuse the slots of unloaded models, textures and images ([9508e53](https://github.com/Artmann/super/commit/9508e53b1fb3ae96c476108083ea53e86f75bd12))
* review findings across the game UI ([55ebe4c](https://github.com/Artmann/super/commit/55ebe4ccb06fddc6489d26c11190ffd8b4f4b32d))
* stream uploads until a per-frame time budget is used ([9669c83](https://github.com/Artmann/super/commit/9669c83222f979167eb467beac531ffe9dc86025)), closes [#203](https://github.com/Artmann/super/issues/203)
* UI clock moves for trees updated by hand, and toasts keep their own cards ([82f60c2](https://github.com/Artmann/super/commit/82f60c26b6d79ebfaa0da93bffa65c8635c8fa0f))

## [2.1.0](https://github.com/Artmann/super/compare/v2.0.1...v2.1.0) (2026-11-21)


### Features

* bake the grade into a colour table, with artist LUTs ([bbf733f](https://github.com/Artmann/super/commit/bbf733f6922e671e0852ac7db1b5c6fbebabc775))
* grass fields on terrain ([cb93c4b](https://github.com/Artmann/super/commit/cb93c4b461c903aaf66798e94bfab1e1dab1b537))
* grass in tufts with varied colour, carried further at three details ([81fc060](https://github.com/Artmann/super/commit/81fc06049a2494817e5b4e7bc280c0efefdd61f5))
* lens flare ([99d7b9f](https://github.com/Artmann/super/commit/99d7b9fe3c333cee9ccbb161cee8fe69ae812d14))
* look presets with art style blending and retro pixels ([c431d3f](https://github.com/Artmann/super/commit/c431d3fae3d632fe22085218bcd93896b2431f42))
* oil-paint look from an anisotropic Kuwahara filter ([467168b](https://github.com/Artmann/super/commit/467168bbd4aba7f0e545235eec5c7e2a2573db1a))
* planar reflections ([32bfbd3](https://github.com/Artmann/super/commit/32bfbd30187eea13815079dd28b12fb931412207))
* screen effects driven from play ([91555ec](https://github.com/Artmann/super/commit/91555ec2a2f3577b348a0bae651d69dd06bd64e0))
* volumetric clouds with ground shadows and sky captures ([acfc0b8](https://github.com/Artmann/super/commit/acfc0b8aee2adb81ea79f6bc3646c0586ceba03a))


### Bug Fixes

* brighter pastel Candy, broader Painterly strokes, readable Horror and a warm faded VHS ([b42e1f6](https://github.com/Artmann/super/commit/b42e1f6721379be11ccc9facb27311c561e63160))
* build Super.Materials in the engine's configuration so dotnet watch works on a game that builds Super in Release ([1298f30](https://github.com/Artmann/super/commit/1298f3049db89085f94f66bbd5ac44c93a00cb66)), closes [#175](https://github.com/Artmann/super/issues/175)
* ease a look's paint and clouds in from what the game had ([eb58b10](https://github.com/Artmann/super/commit/eb58b10404301312873ddd8de147c03cae172bc6))
* free an artist's colour table when its content unloads ([002a4f7](https://github.com/Artmann/super/commit/002a4f74cf3abd29ebb46d750becf76aa2e970bc))
* group the lens settings so PostSettings stays small ([a8d1356](https://github.com/Artmann/super/commit/a8d13561801aec1c606a4548ee9740fd1b1cb376))
* keep NaN tangents from zero-area triangles out of the lighting and AO history ([b00e051](https://github.com/Artmann/super/commit/b00e0517e41a66074f235cdc1a811021b725453e)), closes [#145](https://github.com/Artmann/super/issues/145)
* march the clouds over their picture's own size and keep their targets once made ([78fad35](https://github.com/Artmann/super/commit/78fad359caed5691091a06eef4f85b64676ba18c))
* mirror orthographic cameras with depth reaching the highest corner they see ([e4f8896](https://github.com/Artmann/super/commit/e4f8896a94bd5df9c853d377494f18ca9600d725))
* name the struct the flare visibility shader must match ([3f7cdb8](https://github.com/Artmann/super/commit/3f7cdb86d1d2c4f0c725f21f2a1e9350bb5c2314))
* share the G-buffer's foliage and motion marks between surfaces and grass ([fe109a6](https://github.com/Artmann/super/commit/fe109a676a78d1d9030b1054dcaa8b564f672c1f))

## [2.0.1](https://github.com/Artmann/super/compare/v2.0.0...v2.0.1) (2026-11-20)


### Bug Fixes

* make and dispose a Physics under the lock joltc's shared state needs ([3969ed4](https://github.com/Artmann/super/commit/3969ed43dfcd0f74b9a2362002e0cd3140aca777))
* upgrade JoltPhysicsSharp so a disposed Physics frees its native system ([a2039f8](https://github.com/Artmann/super/commit/a2039f8cfd621341b6c881c78aefc3bd0fd5672a))

## [2.0.0](https://github.com/Artmann/super/compare/v1.6.0...v2.0.0) (2026-11-20)


### ⚠ BREAKING CHANGES

* lights, sky, shadows, occlusion, finish and outlines as components, and rename SunLight to Sun
* draw the world before Draw and make Draw optional
* the Smoothed component is gone. Remove it from spawns, and use world.Teleport where an entity jumps.
* make the world part of Super and register it for every game
* Renderer.CreateMesh, DestroyMesh, CreateDrawItem, CreateModel, DestroyModel, BoundsOf, CreateTexture, CreateTextureArray, DestroyTexture, DestroyTextureArray, SetOverlayAtlas, CreateMaterial, UpdateMaterial, DestroyMaterial, CreateSurfaceShader and ReloadShaders moved to Renderer.Assets with the same names and arguments. Renderer.CreateSkyImage stays on Renderer, next to SetEnvironment.
* Renderer.Bake, BakeChunk, Bakes and AutoBake moved to Renderer.Baking. Renderer.BakeFadeSeconds is now Renderer.Baking.FadeSeconds, MaxBakeFadeSeconds is RendererBaking.MaxFadeSeconds, LastBakeFrame is Renderer.Baking.LastFrame and BakeProgress is Renderer.Baking.Progress.
* Renderer.GpuTimes, GpuWork, WaitMilliseconds, DrawnTriangles, GpuIdleWaits and UpscalerVersion moved to Renderer.Stats. Renderer.AddReflectionProbe, UpdateReflectionProbe, ReflectionProbeWaiting, RemoveReflectionProbe, ClearReflectionProbes, ReflectionProbeCount, ReflectionCapturesDrawn and ReflectionLightingHash are now Add, Update, Waiting, Remove, Clear, Count, CapturesDrawn and LightingHash on Renderer.Reflections. Renderer.ReflectionLightsHash is now RendererReflections.LightsHash, and Renderer.MaxReflectionProbes is RendererReflections.MaxProbes.
* Renderer.Vsync, ShadowResolution, MaxShadowCascades, VolumetricFogCellSize, VolumetricFogSlices, MeshDetailScale, RenderScale, ReflectionResolution, OcclusionResolution, Upscaler, ProbeQuality and MeasureGpu are on Renderer.Settings. Renderer.MinMeshDetail, MaxMeshDetail, MinRenderScale, MaxRenderScale, CheckRenderScale and SceneSize are on RenderSettings.
* ModelData.Read, ReadRig and ReadMeshNames are ModelFile.Read, ReadRig and ReadMeshNames. ModelData.ToBytes() and ToBytes(share) are one method with an optional share.
* TextureData.KeepAlphaCoverage is CutoutCoverage.Keep, TextureData.AlphaCoverage is CutoutCoverage.Of, TextureData.ProductThreshold and PartnerAlpha are CutoutCoverage.ProductThreshold and PartnerAlpha, and TextureData.WidenRoughness and WidenedRoughness are RoughnessWidening.Widen and Widened.
* Material's texture and shader fields moved into groups. BaseColorTexture, NormalTexture, SurfaceTexture, EmissiveTexture and OcclusionTexture are Textures.BaseColor, .Normal, .Surface, .Emissive and .Occlusion. HeightTexture and HeightDepth are Height.Texture and Height.Depth. DetailColorTexture, DetailNormalTexture and DetailScale are Detail.Color, .Normal and .Scale. Ior and SoftEdge are Glass.Ior and Glass.SoftEdge. MaskTexture, Wear and Dirt are Weathering.Mask, .Wear and .Dirt. Shader, ShaderParameters, ShaderTextures and ShaderArrays are Custom.Shader, .Parameters, .Textures and .Arrays. Material.SoftEdgeProblem, TranslucencyProblem and WindProblem are MaterialProblems.SoftEdge, Translucency and Wind. FrameView's fields moved too: EnvironmentIntensity, Sky and ShowEnvironment are Environment.Intensity, .Sky and .ShowAsBackground. BackgroundRadiance and BackgroundFadeStart, End, Origin and Color are Background.Radiance, .FadeStart, .FadeEnd, .FadeOrigin and .FadeColor. Occlusion, Bounce and Outlines are ScreenSpace.Occlusion, .Bounce and .Outlines. Fog, Water, Puddles and Wind are Weather.Fog, .Water, .Puddles and .Wind. Post, Transition and DebugView are Picture.Post, .Transition and .DebugView. Overlay, Particles, Decals and FogVolumes are Extras.Overlay, .Particles, .Decals and .FogVolumes. BakedSpace and BakedChunks are Baked.Space and Baked.Chunks.
* the struct Tween<T> is now TweenValue<T>. Code that names the type, such as a field `Tween<float> Height`, becomes `TweenValue<float> Height`. Code that only calls Tween.Between, Tween.Sequence or Tween.Parallel and keeps the result in `var` needs no change.
* BakeInputHash.Space(bakeIds, lights, space, environment, sun, settings, placedChunks) is now BakeInputHash.Space(bakeIds, BakeInputHash.SpaceLights(lights, sun), space, environment, settings, placedChunks); the hashes are unchanged. ShadowMaskChannels.Assign(space, suns, lights, sunChannels, lightChannels, unassigned) is now ShadowMaskChannels.Assign(space, suns, lights), whose result holds Suns, Lights and Unassigned.
* every Graphics setting moved into a group, and so did its JSON profile key.
    - Screen: Vsync, MaxFramesPerSecond, RenderScale, Upscaler, AntiAliasing.
    - Shadowing: SunShadows, ShadowResolution, ShadowCascades, ContactShadows, LightShadows.
    - Lighting: LocalLights, LightProbes, ProbeQuality, AmbientOcclusion, OcclusionResolution, ScreenBounce,
      OcclusionHistory, Reflections, ReflectionResolution, MultiscatterSpecular, Specular, EnvironmentLight, Emissive.
    - Atmosphere: Fog, Haze, AerialPerspective, Stars, Underwater, FogVolumes, VolumetricFog,
      VolumetricFogCellSize, VolumetricFogSlices.
    - Surfaces: Materials, WearAndDirt, HeightMaps, Puddles, Wind, Decals, Subsurface, Particles.
    - Picture: Bloom, AutoExposure, DepthOfField, Vignette, Grain, Sharpening, ColorGrading.
    - Baking: BakedLighting, BakeOnArrival, BakeBudget.
    - Drawing: MeshDetail, Culling, SimplerModels, DepthFirst, Fades.
    In code, graphics.Bloom becomes graphics.Picture.Bloom, and new Graphics { Bloom = false } becomes
    new Graphics { Picture = { Bloom = false } }. In a JSON profile, { "Bloom": false } becomes
    { "Picture": { "Bloom": false } }; a saved profile has to be saved again or moved into groups by hand.
    DebugView, For, Fastest, Recommend, Apply, Save, ToJson, Load and FromJson stay on Graphics.
* some Content methods moved to parts of it.
    - content.Sound(name), content.Ambience(name) -> content.Sounds.Sound(name), content.Sounds.Ambience(name).
    - content.Image(name), content.Image(width, height, pixels), content.Unload(GameImage) ->
      content.UiImages.Image(...), content.UiImages.Unload(image).
    - content.Meshes(model, names), content.MeshNames(model), content.IsReady(model), content.Unload(ModelRef) ->
      content.Models.Meshes, content.Models.MeshNames, content.Models.IsReady, content.Models.Unload.
    - content.Unload(TextureRef) stays on Content.
* View's API moved.
    - view.Sun, view.Shadows -> view.Lights.Sun, view.Lights.Shadows.
    - view.PointLight(key, position, color, range, shadows, radius, volumetric, mode) ->
      view.Lights.Point(key, new PointLight(position, color, range) { Shadows, Radius, Volumetric, Mode }).
    - view.SpotLight(key, position, direction, color, range, inner, outer, ...) ->
      view.Lights.Spot(key, new SpotLight(position, direction, color, range) { InnerAngle, OuterAngle, ... }).
    - view.AmbientOcclusion, ScreenBounce, LightProbes, BakedLighting, BakedChunk and ReflectionProbe ->
      view.Indirect.<same name>.
    - view.Sky, Water, Puddles and Wind -> view.Surroundings.<same name>.
    - view.Particles, Decal, FogVolume, Finish and Outlines -> view.Effects.<same name>.
    - view.Model(key, model, transform, color, swim, pose, meshes, isStatic, fade) and the other overloads ->
      view.Model(key, model, transform, color), view.Model(key, model, transform, new ModelOptions { Color, Swim,
      Meshes, Static, Fade }), view.Model(key, model, transform, pose, options) and
      view.Model(key, animator, transform, options).
    - view.Ghost(key, model, transform, meshes, color, opacity) ->
      view.Model(key, model, transform, new Ghost(color, opacity), meshes).
    - View.DefaultSunSize and View.MaxSunSize -> ViewLights.DefaultSunSize and ViewLights.MaxSunSize.
* Surface settings moved.
    - HeightTexture and HeightDepth -> Height = new HeightMap(texture, depth).
    - DetailColorTexture, DetailNormalTexture, DetailScale and DetailMask ->
      Detail = new DetailMap { ColorTexture, NormalTexture, Scale, Mask }.
    - OcclusionTexture and OcclusionOnUv2 -> Occlusion = new OcclusionMap(texture, OnUv2: true).
    - Foliage = true and Translucency -> Foliage = new Foliage(Translucency: 0.5f).
    - Outline, WorldVariation, Dithered, Puddles and NoDecals = true ->
      Features = SurfaceFeatures.Outline | SurfaceFeatures.Puddles | ...
    - Shader, Parameters, ShaderTextures and ShaderArrays ->
      Shader = new SurfaceShader(content.Shader("name")) { Parameters, Textures, Arrays }.
    - Surface.MaxParameters and Surface.MaxShaderTextures -> SurfaceShader.MaxParameters and
      SurfaceShader.MaxTextures.
* animator.Play, Stop, IsPlaying, TimeOf and Crossed are now animator.Moves.Play, Stop, IsPlaying, TimeOf and Crossed. pose.SetJoint, Turn, ClearJoints, JointIndex and HasSetJoints are now pose.Joints.Set, Turn, Clear, Index and AnySet.
* Burst, Over, Pulses, FromPoint, FromLine, FromBox, FromDisc, FromSphere, Velocity, Outward, Scatter, Cone, Drag, Gravity, Wind, Wobble, Swirl, Size, Color, Gradient, Opacity, Glow, Fade, Flicker and Spin are now extension methods on ParticleEmitter in ParticleSpawning, ParticleMotion and ParticleLooks. Calls such as emitter.Drag(2f) compile unchanged with using Super; code that names them as ParticleEmitter members, such as a cref, uses the new classes.
* Shot.Orbit(seconds, subject, radius, height, fromAngle, toAngle, ...) is now Shot.Orbit(seconds, subject, new OrbitPath(radius, height, fromAngle, toAngle), ...). tween.Seconds, Delay, Easing, Curve, Repeat and Times are now tween.Timing.Seconds and so on; set them with After, Ease, Loop and Yoyo, or with `with { Timing = ... }`.
* input.MousePosition, MouseDelta, Scroll, MouseOverUi and MouseRay(camera) are now input.Mouse.Position, Delta, Scroll, OverUi and Ray(camera). input.CaptureMouse is input.Mouse.Locked, and input.HideCursor and input.Cursor are input.Mouse.HideCursor and input.Mouse.Cursor. input.Stick, Trigger, GamepadConnected and DeadZone are input.Gamepad.Stick, Trigger, Connected and DeadZone. Mouse.Delta and Mouse.Scroll bindings are Binding.MouseDelta and Binding.MouseScroll.
* a cooker's input.Recall, input.Keep and input.HasStepCache are now input.StepResults.Recall, input.StepResults.Keep and input.StepResults.HasCache.
* Physics's per-entity calls moved to its parts: Velocity, AngularVelocity, SetVelocity, SetAngularVelocity, Push, AddForce and AddTorque to physics.Bodies; Move to physics.Characters; Raycast, RaycastAll, ShapeCast, ShapeCastAll and Overlap to physics.Queries; Entered, Exited and Inside to physics.Triggers; IsFaceUp and PushPart to physics.Ragdolls, and RagdollShapes became physics.Ragdolls.Shapes. Step, Sync, Gravity, Count, Contacts and the constants stay on Physics. The message for a dynamic Body with a Character now names Physics.Characters.Move.
* Gray.Add, Subtract, Multiply, Min, Max, Warp, DirectionalWarp and SlopeBlur are no longer instance methods of Gray. Calls written as image.Add(other) still compile, since the extension classes are in Super.Materials. Code compiled against the old assembly must be rebuilt, and a call through the type, such as typeof(Gray).GetMethod("Add"), must use GrayArithmetic or GrayWarps.

### Features

* decals, fog volumes, reflection captures and baked pieces as components ([860b0c6](https://github.com/Artmann/super/commit/860b0c60cceabf4fd06467dd627b78864f02fb8f))
* describe static entities once and add world.Changed ([e358ddf](https://github.com/Artmann/super/commit/e358ddf35aa30d5828ae305fe0764d6b05740880))
* destroying an entity destroys its children, and world.Children lists them ([37eb108](https://github.com/Artmann/super/commit/37eb1082d23bcc1574af5bdfa6da9492e9d0e280))
* draw the frame through the newest Camera entity ([a58ffaa](https://github.com/Artmann/super/commit/a58ffaa5bb24a60fb5d02d9c3007088e50882bdd))
* draw the world before Draw and make Draw optional ([4782069](https://github.com/Artmann/super/commit/47820690ca6ab463546b8bf8573bd975f4c5ccfa))
* Emitter plays a particle effect for as long as it's there ([8f07617](https://github.com/Artmann/super/commit/8f07617875a7d2e2483714fb8e9a147a8f609f67))
* Ghost and Hidden components ([37ea33a](https://github.com/Artmann/super/commit/37ea33a9cc3dbae40472d6246c2088f7f9e6306f))
* Go to a scene through a transition ([de7a165](https://github.com/Artmann/super/commit/de7a165b12b15ae8d53c2e709240e1b8e29e8708))
* Jumper, Burst, OnRig, Only and a transition on Rebuild, with Skylark and its guide moved onto them ([9ba13ff](https://github.com/Artmann/super/commit/9ba13fff760ae7b3f3552f7a0e6c88ed74a0157d))
* lights, sky, shadows, occlusion, finish and outlines as components, and rename SunLight to Sun ([c492927](https://github.com/Artmann/super/commit/c492927af100b578366eaa67829789f6e948aa55))
* make the world part of Super and register it for every game ([802bb03](https://github.com/Artmann/super/commit/802bb0311bb62199b4119c522fe596298b9ce8b3))
* Parent can name a bone of an animated parent ([04f4868](https://github.com/Artmann/super/commit/04f4868a1106145b21018be2b2e67004a8751099))
* queue world changes made during a query instead of throwing ([97c938c](https://github.com/Artmann/super/commit/97c938c4c29b9cad96d84fe9439a16b9cb538fcb))
* raise a world's limit to 256 component types ([805e7c0](https://github.com/Artmann/super/commit/805e7c0f3f0c9d2dffdf5f1220e97bad7b004cab))
* react when a component lands on or leaves an entity ([cffd2f6](https://github.com/Artmann/super/commit/cffd2f6984cb1685fdceac6e97267c10f284700b))
* Scenes swap what's in the world at the end of a tick ([c927843](https://github.com/Artmann/super/commit/c9278437d5e0c58cc4d91b8734d0e3bc120dc221))
* screen bounce, light probes, baked lighting, water, puddles and wind as components ([6542169](https://github.com/Artmann/super/commit/6542169e87de82b187bffa94787476f04cfacc70))
* sharper primitives: five-component Spawn, Count and Single, ground velocity, trigger views by component, action steps in scripts, Game.Run ([c556871](https://github.com/Artmann/super/commit/c5568719b27948a8a558af2613bf533d6b25acbc))
* Skylark, a 3D platformer example with a guide ([77c02cc](https://github.com/Artmann/super/commit/77c02cc4472a90bfc315386858df4b9e876b18d5))
* smooth every moving entity between ticks and remove Smoothed ([e827405](https://github.com/Artmann/super/commit/e8274058174320828b91076cfd624b89055ee59d))
* spawn an entity with its components in one call, with required components ([ef0bf2b](https://github.com/Artmann/super/commit/ef0bf2bfbfcdf83f164a8846c14d8662be6bff69))
* Spawn takes any number of components, or an array of them ([8d67122](https://github.com/Artmann/super/commit/8d671222d7900f7ec9f117b3a3172c0200a73e85))
* Systems run a game's systems in order ([c9ec03c](https://github.com/Artmann/super/commit/c9ec03c531286d4fce925d2f581a9a25306ffdcd))
* Systems use the game's own registered system ([f997a04](https://github.com/Artmann/super/commit/f997a0490f4e3fb36b1c4909bc955aa61bafd864))


### Bug Fixes

* Draw can replace the world's baked space, and keys shared with entities are documented ([7d1b6f5](https://github.com/Artmann/super/commit/7d1b6f5bceeca65f2acd04740b3e83f74671bdf9))
* expect the bake fade's range message to name FadeSeconds ([fa70c3b](https://github.com/Artmann/super/commit/fa70c3b16fed350381172adda380464033a3400b))
* give the probe pick benchmark room for CI runners ([8de2236](https://github.com/Artmann/super/commit/8de2236f1a96f08954be0b3d5729b68dc20821d6))
* keep queued adds and removes in order and start smoothing afresh ([6d88dd5](https://github.com/Artmann/super/commit/6d88dd5f862bbabc21a00b176248c9f351e8e302))
* name view.Indirect.BakedLighting in the bake's missing space error ([0bbc339](https://github.com/Artmann/super/commit/0bbc33982a46f7ec317868d5b89e275489f74f1d))
* Rebuild after a pending Go keeps the Go ([786230d](https://github.com/Artmann/super/commit/786230df7b048421001c16f6b15774bf3232a803))
* run a queued add's OnAdded before the same type is removed ([062260c](https://github.com/Artmann/super/commit/062260cdbbc156b7c95948231bc85c72d3d17eff))
* time draw picking against measuring, not copying ([4e00d8d](https://github.com/Artmann/super/commit/4e00d8daa05ccc0c719306a6ceebe7e0fa70279f))


### Performance Improvements

* group draws by look, pick probes by number and measure draws once a frame ([a76a6c9](https://github.com/Artmann/super/commit/a76a6c96eac991d47e47d62c5ba6ec553e508057))
* spawn in one move and find children through an index ([d94eb74](https://github.com/Artmann/super/commit/d94eb74fa620dafb28ac5120cf7cd62adddc0cd9))


### Code Refactoring

* give CookInput's step results and file reads their own classes ([eacb530](https://github.com/Artmann/super/commit/eacb53015e20e0a936fa31800f3980730dd84847))
* give Shot.Orbit an OrbitPath and tweens a TweenTiming ([371584d](https://github.com/Artmann/super/commit/371584de58656bb706394e017b4b81f2fa6b5eac))
* group a Surface's height, detail, occlusion, foliage, shader and switches ([c3467b0](https://github.com/Artmann/super/commit/c3467b0a285c8715be0ec165be6193909724e4c7))
* group the Graphics settings ([b02e2fd](https://github.com/Artmann/super/commit/b02e2fd8a4c9297d1a7a8ec0c1fdb836167d85a4))
* group the renderer's baked lighting into Renderer.Baking ([0ca5b4a](https://github.com/Artmann/super/commit/0ca5b4af14e230ca436aad82e716bab9ce3cedda))
* group the renderer's meshes, textures and materials into Renderer.Assets ([3f103b1](https://github.com/Artmann/super/commit/3f103b1949f2397ffcdb32f514c2ce86d09468a3))
* group the renderer's stats and reflection probes ([95ce5f0](https://github.com/Artmann/super/commit/95ce5f09c1d6c125bd8125aa84df63b39acd9d32))
* move Gray's arithmetic and warp shorthands to extension classes, and group node settings ([aa744f3](https://github.com/Artmann/super/commit/aa744f3e16a17c04ecbe6d03b107d4aae776b6da))
* move TextureData's mip filter, cut-out coverage and roughness widening into their own types ([bfd2893](https://github.com/Artmann/super/commit/bfd28931c19f836ba37e38927c4c2a307683a77e))
* move the renderer's settings into RenderSettings ([bfa892d](https://github.com/Artmann/super/commit/bfa892d77a86bdbbcee504d975768b7a15d2500e))
* read and write .rmodel files through ModelFile ([c8fa024](https://github.com/Artmann/super/commit/c8fa024a660bfc86e884fd82b86a6ac06afec5d5))
* rename the tween struct Tween&lt;T&gt; to TweenValue&lt;T&gt; ([b9b6c3d](https://github.com/Artmann/super/commit/b9b6c3d5d892249ad4799574171b48ed529277f5))
* split Content into its items, sounds, interface images, models and catalogs ([e30a07a](https://github.com/Artmann/super/commit/e30a07a251c1e8367824bc8588079710cf79c25b))
* split Input into keys, Mouse and Gamepad ([cc9de9e](https://github.com/Artmann/super/commit/cc9de9e8a5d45e976cce402ea9df1e87770fc4bc))
* split ParticleEmitter's node calls and stages into their own types ([4cde48d](https://github.com/Artmann/super/commit/4cde48d731df439913390e21191b7a68151c0a05))
* split Physics into bodies, characters, queries, triggers and ragdolls parts ([8fb92c4](https://github.com/Artmann/super/commit/8fb92c48eb2131c81b2eccf66933b9b904f55ed4))
* split the animator, pose and rig into focused parts ([e13e73d](https://github.com/Artmann/super/commit/e13e73dba9251cad4dc6111e87cff35897d96d76))
* split the lightmap packer, the space input hash and the space mask channels ([8501a2e](https://github.com/Artmann/super/commit/8501a2eb287335a556a7ac137d56a2954f510d46))
* split Types.cs and group Material's and FrameView's fields ([65382d7](https://github.com/Artmann/super/commit/65382d730d8b00eecae05b45328d0442962165d1))
* split View into lights, indirect light, surroundings and effects ([2da12c1](https://github.com/Artmann/super/commit/2da12c176e12cb54557ecb81d1e16a81c3e31804))

## [1.6.0](https://github.com/Artmann/super/compare/v1.5.0...v1.6.0) (2026-11-18)


### Features

* let a game pick the stats panel's key or turn it off ([6841eba](https://github.com/Artmann/super/commit/6841eba0a6955b0cf5ee9cb2a5e70d9e1cd43b5f))
* show an engine stats panel with F3 or --stats ([76943bf](https://github.com/Artmann/super/commit/76943bf927b414d879d4f25f8b5e88303e330ff2))


### Performance Improvements

* a flickering light no longer re-marks the light probes round it every frame ([eda57db](https://github.com/Artmann/super/commit/eda57db62505f5ad561bbf32b179584c2d9fe900))
* keep still lamp shadows between frames and walk one AO slice at full resolution ([3add6f5](https://github.com/Artmann/super/commit/3add6f5e7b55af0dd68774a82ad95893377bc7b1))

## [1.5.0](https://github.com/Artmann/super/compare/v1.4.0...v1.5.0) (2026-11-18)


### Features

* 64 reflection probes that update during play without a hitch ([#139](https://github.com/Artmann/super/issues/139)) ([c97b92a](https://github.com/Artmann/super/commit/c97b92a9a0469eeef9b2c6a21884dff506ffed0e))
* animation events from the import settings and from code ([#136](https://github.com/Artmann/super/issues/136)) ([88ccdeb](https://github.com/Artmann/super/commit/88ccdebd28777bab56d4d9e54e498d6621ee4d89))
* sounds tied to animation events, such as footsteps ([#138](https://github.com/Artmann/super/issues/138)) ([eec1699](https://github.com/Artmann/super/commit/eec16991cb146e3b02a7f9c1fbe8198d41617019))

## [1.4.0](https://github.com/Artmann/super/compare/v1.3.1...v1.4.0) (2026-11-17)


### Features

* change the sky every frame without waiting for the GPU ([#124](https://github.com/Artmann/super/issues/124)) ([63645b0](https://github.com/Artmann/super/commit/63645b0b3726583870588bbf47a585ff59c4f2f6))
* moon and stars in the night sky; Hamlet on the physical sky ([#131](https://github.com/Artmann/super/issues/131)) ([73ebade](https://github.com/Artmann/super/commit/73ebadec0fd351550c689a4f493c3fb2816555cc))
* photographed HDRI skies with rotation and exposure ([#132](https://github.com/Artmann/super/issues/132)) ([f5d7ad2](https://github.com/Artmann/super/commit/f5d7ad29f013aa543dfc63c0b98db148b7f74611))
* physical sky that follows the sun ([#129](https://github.com/Artmann/super/issues/129)) ([3ea2014](https://github.com/Artmann/super/commit/3ea20145253a785f16b15003fc3decef5e88efc0))
* steadier, crisper ambient occlusion with a history over frames ([#134](https://github.com/Artmann/super/issues/134)) ([15df740](https://github.com/Artmann/super/commit/15df74028dd48ae02b426b5ec513acf1937f51ec))


### Bug Fixes

* don't count zero skin weights as a vertex's joints ([#128](https://github.com/Artmann/super/issues/128)) ([381338d](https://github.com/Artmann/super/commit/381338d87539770d78d1271880b5a3de6fab4b13))

## [1.3.1](https://github.com/Artmann/super/compare/v1.3.0...v1.3.1) (2026-11-17)


### Bug Fixes

* **taa:** weigh each frame's sample by how near the pixel's middle it fell ([#125](https://github.com/Artmann/super/issues/125)) ([7126cb7](https://github.com/Artmann/super/commit/7126cb7ce15bbaf13fec8d2a9a8f9d83cf299ba7))

## [1.3.0](https://github.com/Artmann/super/compare/v1.2.1...v1.3.0) (2026-11-17)


### Features

* fog volumes and probe-lit volumetric fog ([#122](https://github.com/Artmann/super/issues/122)) ([168e622](https://github.com/Artmann/super/commit/168e6227d7240497455560f1d01a3a9f26a6c307))
* generated meshes with the same surface share one material ([4120c38](https://github.com/Artmann/super/commit/4120c389c50d3c6d0521c0a18bac21af8a129ebe))
* run on Apple silicon Macs with nothing to set up ([3c7e593](https://github.com/Artmann/super/commit/3c7e59351c2250a5f0ea441564bac6cbc61bb421))
* screen-space bounce light from the occlusion pass ([#123](https://github.com/Artmann/super/issues/123)) ([ad6c377](https://github.com/Artmann/super/commit/ad6c37779ef603c056e632b6b7c88f5a4e6cb48a))

## [1.2.1](https://github.com/Artmann/super/compare/v1.2.0...v1.2.1) (2026-11-15)


### Bug Fixes

* build the cook tool before the solution on CI ([284402d](https://github.com/Artmann/super/commit/284402d8abceccebfa81af34b34bc36769bf04b0))
* fit ragdoll parts to rigs scaled by a joint above the hips ([9978958](https://github.com/Artmann/super/commit/9978958cd215c6fa2a4a00adb431fe8323ce6bef))
* run the loading tests' blocking work on threads of their own ([2459231](https://github.com/Artmann/super/commit/24592312f5756360bdd53b9ffca6ef798bafd436))

## [1.2.0](https://github.com/Artmann/super/compare/v1.1.0...v1.2.0) (2026-11-15)


### Features

* add ragdolls built from characters, and a Cannonball example ([788741b](https://github.com/Artmann/super/commit/788741bfa28969121603c912d116bc63046f062f))
* cook an animation in place with inPlace, so a clip that walks plays on the spot ([b597874](https://github.com/Artmann/super/commit/b59787425271b0b289ad54ed471375f4c8d52ee6))
* fade draws out with distance, dither between simpler versions and soften glass where it meets the scene ([68601cf](https://github.com/Artmann/super/commit/68601cf9d1e5dd2199f2912e63a32f9dbb746fcc))
* fire each Cannonball shot at 80 to 100 percent of 18 m/s, so every shot lands a little differently ([9dbd584](https://github.com/Artmann/super/commit/9dbd584a5984219fffcac256e91569efcad4cd4d))
* fire the Cannonball stuntman 25% harder and move the field out to where he lands ([c1f85db](https://github.com/Artmann/super/commit/c1f85db6745f03bece8998dde580ce00cd532f3b))
* have the Cannonball stuntman rally the crowd after getting up, in place of clapping ([6aeb592](https://github.com/Artmann/super/commit/6aeb592030e0160f83da85681f35bfc2adc91106))
* let characters and chosen materials keep decals off ([#114](https://github.com/Artmann/super/issues/114)) ([e0547dc](https://github.com/Artmann/super/commit/e0547dc3af4935a2b99857fcabd0e3d57a2d2993))
* make the Cannonball stuntman bounce off the ground ([d0b592d](https://github.com/Artmann/super/commit/d0b592de839cc8b171f1fafcdcb121d145ae7013))
* put balls on and around the last wall in Cannonball, and raise the camera over it ([27119e2](https://github.com/Artmann/super/commit/27119e29c22d19d981d3f5f46a1a2670b9d1654e))
* read occlusion maps through either UV set ([#112](https://github.com/Artmann/super/issues/112)) ([c5e0a4c](https://github.com/Artmann/super/commit/c5e0a4c5bee58d84ba36482eb80e386dd98bf108))


### Bug Fixes

* find MoltenVK on macOS, so the renderer starts there for working on the engine ([2800ab2](https://github.com/Artmann/super/commit/2800ab23de29666904859f4646c415608e01c2ac))
* follow the cannonball from ahead and above, so the wall doesn't hide the landing ([d735561](https://github.com/Artmann/super/commit/d735561e39b13e1f8b770bfa1cc728085990c4d8))
* follow the cannonball from behind and above, so the camera looks over the wall ([0e077db](https://github.com/Artmann/super/commit/0e077db984ccfa61461459de08869df7c0dc8c55))
* keep UiPointer's size in the Roe baseline as Windows counts it ([5dd2929](https://github.com/Artmann/super/commit/5dd2929d951cc57a9820b011af51451986b0b388))
* leave the Cannonball tests out on CI, which doesn't have the Mixamo stuntman ([f1c397c](https://github.com/Artmann/super/commit/f1c397c1281f5ad44108c128ede3fe5c7f464ed1))
* let a ragdoll's legs collide with each other ([1329557](https://github.com/Artmann/super/commit/132955742782bd41abba4361403cda9cd4cc0b89))

## [1.1.0](https://github.com/Artmann/super/compare/v1.0.0...v1.1.0) (2026-11-14)


### Features

* switches for subsurface, particles, local lights, haze and water, and exact per-pass shader counts ([#102](https://github.com/Artmann/super/issues/102)) ([2a5b854](https://github.com/Artmann/super/commit/2a5b85421bc1be2378d6e057ab2293709250fde1))


### Bug Fixes

* let a state change asked for in OnExit run after the one being made, and bring the design notes up to date ([530d8ff](https://github.com/Artmann/super/commit/530d8ff64c454baf1d39013fb69317af34b477a6))
* name the drag's mouse button Pressed, so Roe stops tying it to the Button view ([f9f838f](https://github.com/Artmann/super/commit/f9f838fade0fa649a88ff7b1934db869e3859428))
* name the drag's preview Floating, so Roe stops linking the core to UiPointer ([12ae14c](https://github.com/Artmann/super/commit/12ae14c0585339dd6592420b2fb9fa61d0076cae))
* name UiPointer's gesture records LeftHold and PointerDrag, so Roe stops tying them to the Hold and Drag methods ([911339f](https://github.com/Artmann/super/commit/911339fa3709081a2eed6cae5ec603ffb17f352e))
* pack the cook tool's files once, at the paths it loads them from ([912cc17](https://github.com/Artmann/super/commit/912cc17014ca68e712e5b8c504f6d3244628b32c)), closes [#105](https://github.com/Artmann/super/issues/105)
* rename the drag's fields that Roe tied to other types, and keep the branch's sizes in the baseline after the merge ([7ecfb16](https://github.com/Artmann/super/commit/7ecfb162f7b445405fcef442d9854ce642e1a06e))

## 1.0.0 (2026-11-14)


### Features

* publish the engine as one NuGet package, Super, released by Release Please ([3c175c2](https://github.com/Artmann/super/commit/3c175c2b61117df46d59ca014acab2053de56ea6))


### Miscellaneous Chores

* release 1.0.0 ([9b9f4b6](https://github.com/Artmann/super/commit/9b9f4b68f50ee6e3b4a2dd6521db1fbfcf72f989))
