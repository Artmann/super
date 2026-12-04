// A generated mesh's channels: four numbers per channel per vertex, from GeneratedMesh.Channels, blended across each
// triangle like a UV. A surface shader that includes this reads them, and the renderer then draws it with
// gbuffer_channels.vert; see SceneDraws.ChannelVertices. Every mesh drawn with such a shader must have channels.
layout(location = 11) in vec4 inChannel0;
layout(location = 12) in vec4 inChannel1;
layout(location = 13) in vec4 inChannel2;
layout(location = 14) in vec4 inChannel3;
