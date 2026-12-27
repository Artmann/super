// The page's side of the browser's GPU layer: it holds the WebGPU device and every object the C# side makes on it, by
// the id the C# side gave it, and plays each frame's command words into one command encoder. A bind group's layout on
// the web comes from the shaders of the pipeline it is made for and from what it binds, so pipelines are made at the
// first draw that uses them, for the layouts of the groups set then. See "Bind groups on the web" in docs/design/gpu-layer.md.

let device = null;
let adapterName = 'WebGPU';
let context = null;
let canvas = null;
let canvasView = 0;
let configured = false;

const textures = new Map();
const views = new Map();
const buffers = new Map();
const samplers = new Map();
const shaders = new Map();
const pipelines = new Map();
const groups = new Map();
const layouts = new Map();
const pipelineLayouts = new Map();
const captures = [];

// The words a frame's commands are written as, in CommandList's order.
const Command = {
  BeginRenderPass: 1,
  EndPass: 2,
  SetPipeline: 3,
  SetBindGroup: 4,
  SetVertexBuffer: 5,
  SetIndexBuffer: 6,
  SetViewport: 7,
  SetScissor: 8,
  SetConstants: 9,
  Draw: 10,
  DrawIndexed: 11,
  BeginComputePass: 12,
  Dispatch: 13,
  ClearBuffer: 14,
  DrawIndirect: 15,
  CopyBuffer: 16,
  WriteTimestamp: 17,
  CopyTextureToBuffer: 18,
  CopyTextureToTexture: 19,
  DrawIndexedIndirect: 20,
};

// LoadOp: Load, Clear, DontCare. WebGPU has no "don't care", and clearing is the cheapest of the two it has.
const loadOps = ['load', 'clear', 'clear'];

// Constants go in group 3, binding 0, a block of this many bytes a draw, at an offset of the ring WebGPU allows.
const constantsGroup = 3;
const constantsSize = 256;
const ringSize = 64 * 1024;

const bits = new Int32Array(1);
const floats = new Float32Array(bits.buffer);
const asFloat = word => {
  bits[0] = word;
  return floats[0];
};

// Copies what a .NET memory view covers, without keeping a view of the runtime's memory, which can move.
const bytesOf = view => (view._unsafe_create_view ? view._unsafe_create_view() : view.slice());

export function init(gpuDevice, info, page) {
  device = gpuDevice;
  canvas = page;
  adapterName = [info?.vendor, info?.architecture, info?.description].filter(part => part).join(' ') || 'WebGPU';
  context = canvas.getContext('webgpu');
  device.addEventListener('uncapturederror', event => {
    const errors = (window.superGpuErrors ??= []);
    if (errors.length < 20) {
      errors.push(event.error.message);
      console.error(`WebGPU: ${event.error.message}`);
    }
  });
}

export const imports = {
  adapterName: () => adapterName,
  maxTextureSize: () => device.limits.maxTextureDimension2D,
  // Whether the page got an optional WebGPU feature for the device, which the renderer does without otherwise.
  hasFeature: name => device.features.has(name),
  createTexture,
  createView,
  destroyTexture,
  writeTexture,
  createBuffer,
  writeBuffer,
  destroyBuffer,
  readBuffer,
  takeRead,
  createSampler,
  createShader,
  createRenderPipeline,
  createComputePipeline,
  destroyPipeline,
  createBindGroup,
  destroyBindGroup,
  useCanvas,
  configure,
  run,
  takeCapture,
};

// Frames handed to the GPU that it hasn't finished yet. The page plays no frame while two wait, so on a GPU slower than
// the display the queue can't grow without end. A growing queue starves the browser's own drawing, which is shared
// with every tab, and the whole browser freezes.
let framesWaiting = 0;

export function frameSent() {
  framesWaiting++;
  device.queue.onSubmittedWorkDone().then(() => framesWaiting--, () => framesWaiting--);
}

export const behind = () => framesWaiting >= 2;

function createTexture(id, width, height, depth, mips, format, usage, dimension) {
  const texture = device.createTexture({
    label: `texture ${id}`,
    size: [width, height, depth],
    mipLevelCount: mips,
    dimension,
    format,
    usage,
  });
  textures.set(id, { texture, format, views: [] });
}

function createView(id, textureId, dimension, baseMipLevel, mipLevelCount, baseArrayLayer, arrayLayerCount) {
  const made = textures.get(textureId);
  const view = made.texture.createView({ dimension, baseMipLevel, mipLevelCount, baseArrayLayer, arrayLayerCount });
  views.set(id, { view, format: made.format });
  made.views.push(id);
}

function destroyTexture(id) {
  const made = textures.get(id);
  if (!made) {
    return;
  }

  made.views.forEach(view => views.delete(view));
  made.texture.destroy();
  textures.delete(id);
}

function writeTexture(id, mipLevel, layer, firstRow, width, rows, bytesPerRow, bytes) {
  device.queue.writeTexture(
    { texture: textures.get(id).texture, mipLevel, origin: { x: 0, y: firstRow, z: layer } },
    bytesOf(bytes),
    { bytesPerRow, rowsPerImage: rows },
    { width, height: rows, depthOrArrayLayers: 1 });
}

function createBuffer(id, size, usage, read) {
  const buffer = device.createBuffer({ label: `buffer ${id}`, size, usage });
  const made = { buffer, size };
  if (read) {
    // WebGPU maps only a buffer that is nothing but a copy's destination, so a read goes through one of the page's own.
    made.staging = device.createBuffer({ size, usage: GPUBufferUsage.MAP_READ | GPUBufferUsage.COPY_DST });
    made.state = 'idle';
  }

  buffers.set(id, made);
}

function writeBuffer(id, offset, bytes) {
  device.queue.writeBuffer(buffers.get(id).buffer, offset, bytesOf(bytes));
}

function destroyBuffer(id) {
  const made = buffers.get(id);
  if (!made) {
    return;
  }

  made.buffer.destroy();
  made.staging?.destroy();
  buffers.delete(id);
}

// Asks for the buffer's bytes as they are once the next work submitted has run.
function readBuffer(id) {
  const made = buffers.get(id);
  if (made.state !== 'mapping') {
    made.state = 'asked';
  }
}

function takeRead(id, view) {
  const made = buffers.get(id);
  if (made.state !== 'ready') {
    return false;
  }

  view.set(made.bytes.subarray(0, view.length));
  made.bytes = null;
  made.state = 'idle';
  return true;
}

function createSampler(id, linear, repeat, mipmapped, compare, maxAnisotropy) {
  const filter = linear ? 'linear' : 'nearest';
  const address = repeat ? 'repeat' : 'clamp-to-edge';
  const sampler = device.createSampler({
    magFilter: filter,
    minFilter: filter,
    mipmapFilter: mipmapped ? filter : 'nearest',
    addressModeU: address,
    addressModeV: address,
    addressModeW: address,
    lodMaxClamp: mipmapped ? 32 : 0,
    compare: compare ? 'greater-equal' : undefined,
    maxAnisotropy,
  });
  samplers.set(id, { sampler, linear });
}

// Every binding the WGSL declares, by group and binding, and the ids of its override constants.
function declarations(code) {
  const bindings = [];
  const pattern = /@group\((\d+)\)\s*@binding\((\d+)\)\s*var(?:<([^>]+)>)?\s+(\w+)\s*:\s*([^;]+);/g;
  for (const match of code.matchAll(pattern)) {
    const [, group, binding, space, name, type] = match;
    bindings.push({ group: Number(group), binding: Number(binding), space: (space ?? '').replace(/\s/g, ''), name, type: type.trim() });
  }

  const overrides = new Set([...code.matchAll(/@id\((\d+)\)\s*override/g)].map(match => Number(match[1])));
  return { bindings, overrides };
}

function createShader(id, name, code) {
  const module = device.createShaderModule({ label: name, code });
  const stage = name.endsWith('.vert') ? GPUShaderStage.VERTEX : name.endsWith('.frag') ? GPUShaderStage.FRAGMENT : GPUShaderStage.COMPUTE;
  shaders.set(id, { module, name, stage, ...declarations(code) });
}

// What each group of a pipeline's shaders declares, by binding, with the stages that see it.
function declared(stages) {
  const byGroup = new Map();
  for (const shader of stages) {
    for (const binding of shader.bindings) {
      if (!byGroup.has(binding.group)) {
        byGroup.set(binding.group, new Map());
      }

      const group = byGroup.get(binding.group);
      const known = group.get(binding.binding);
      group.set(binding.binding, { ...binding, visibility: (known?.visibility ?? 0) | shader.stage });
    }
  }

  return byGroup;
}

function addPipeline(id, kind, stages, description) {
  const byGroup = declared(stages);
  const constants = byGroup.get(constantsGroup)?.get(0)?.space === 'uniform';
  const lastGroup = Math.max(-1, ...byGroup.keys());
  pipelines.set(id, { kind, stages, description, byGroup, constants, lastGroup, variants: new Map(), name: stages.at(-1).name });
}

function createRenderPipeline(id, json) {
  const description = JSON.parse(json);
  const stages = [shaders.get(description.vertex)];
  if (description.fragment !== 0) {
    stages.push(shaders.get(description.fragment));
  }

  addPipeline(id, 'render', stages, description);
}

function createComputePipeline(id, shader) {
  addPipeline(id, 'compute', [shaders.get(shader)], null);
}

function destroyPipeline(id) {
  pipelines.delete(id);
}

function layoutOf(entries) {
  const key = JSON.stringify(entries);
  let layout = layouts.get(key);
  if (!layout) {
    layout = { key, layout: device.createBindGroupLayout({ entries }) };
    layouts.set(key, layout);
  }

  return layout;
}

const viewDimensions = [
  ['texture_depth_2d_array', '2d-array'], ['texture_depth_cube_array', 'cube-array'], ['texture_depth_cube', 'cube'],
  ['texture_depth_2d', '2d'], ['texture_storage_2d_array', '2d-array'], ['texture_storage_3d', '3d'],
  ['texture_storage_2d', '2d'], ['texture_2d_array', '2d-array'], ['texture_cube_array', 'cube-array'],
  ['texture_cube', 'cube'], ['texture_3d', '3d'], ['texture_2d', '2d'],
];

const dimensionOf = type => viewDimensions.find(([prefix]) => type.startsWith(prefix))[1];

// The layout entry for what the WGSL declares at a binding, given what is bound there.
function layoutEntry(declaration, kind, id) {
  const { binding, visibility, space, type } = declaration;
  if (space.startsWith('uniform')) {
    return { binding, visibility, buffer: { type: 'uniform' } };
  }

  if (space.startsWith('storage')) {
    return { binding, visibility, buffer: { type: space.includes('read_write') ? 'storage' : 'read-only-storage' } };
  }

  if (type.startsWith('sampler_comparison')) {
    return { binding, visibility, sampler: { type: 'comparison' } };
  }

  if (type.startsWith('sampler')) {
    return { binding, visibility, sampler: { type: samplers.get(id).linear ? 'filtering' : 'non-filtering' } };
  }

  const viewDimension = dimensionOf(type);
  if (type.startsWith('texture_storage')) {
    const [format, access] = type.slice(type.indexOf('<') + 1, type.indexOf('>')).split(',').map(part => part.trim());
    const accesses = { write: 'write-only', read: 'read-only', read_write: 'read-write' };
    return { binding, visibility, storageTexture: { format, access: accesses[access], viewDimension } };
  }

  if (type.startsWith('texture_depth')) {
    return { binding, visibility, texture: { sampleType: 'depth', viewDimension } };
  }

  const format = views.get(id).format;
  const unfilterable = format.startsWith('depth') || format === 'r32float';
  const sampleType = type.includes('<u32>') ? 'uint' : type.includes('<i32>') ? 'sint' : unfilterable ? 'unfilterable-float' : 'float';
  return { binding, visibility, texture: { sampleType, viewDimension } };
}

function resourceOf(kind, id) {
  switch (kind) {
    case 1:
      return { buffer: buffers.get(id).buffer };
    case 2:
      return views.get(id).view;
    default:
      return samplers.get(id).sampler;
  }
}

// A bind group for one group of a pipeline, from triples of binding, kind and id. A binding the WGSL doesn't declare
// is left out.
function createBindGroup(id, pipelineId, group, triples) {
  const pipeline = pipelines.get(pipelineId);
  const declaredHere = pipeline.byGroup.get(group) ?? new Map();
  const layoutEntries = [];
  const entries = [];
  for (let at = 0; at < triples.length; at += 3) {
    const [binding, kind, resourceId] = [triples[at], triples[at + 1], triples[at + 2]];
    const declaration = declaredHere.get(binding);
    if (!declaration) {
      continue;
    }

    layoutEntries.push(layoutEntry(declaration, kind, resourceId));
    entries.push({ binding, resource: resourceOf(kind, resourceId) });
  }

  const layout = layoutOf(layoutEntries);
  const bindGroup = device.createBindGroup({ label: `${pipeline.name} group ${group}`, layout: layout.layout, entries });
  groups.set(id, { bindGroup, layout });
}

function destroyBindGroup(id) {
  groups.delete(id);
}

let emptyGroup = null;
function empty() {
  if (!emptyGroup) {
    const layout = layoutOf([]);
    emptyGroup = { layout, bindGroup: device.createBindGroup({ layout: layout.layout, entries: [] }) };
  }

  return emptyGroup;
}

// Each kind's is kept, rather than looked up by its JSON at every draw that picks a pipeline.
const constantsLayouts = {};
function constantsLayout(kind) {
  if (!constantsLayouts[kind]) {
    const visibility = kind === 'render' ? GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT : GPUShaderStage.COMPUTE;
    constantsLayouts[kind] = layoutOf([{ binding: 0, visibility, buffer: { type: 'uniform', hasDynamicOffset: true, minBindingSize: 0 } }]);
  }

  return constantsLayouts[kind];
}

// The ring of constant blocks, in segments of ringSize bytes, each with its group for each kind of pipeline.
const ring = { segments: [], segment: 0, used: 0 };
function constantsSlot() {
  if (ring.used + constantsSize > ringSize) {
    ring.segment++;
    ring.used = 0;
  }

  if (ring.segment === ring.segments.length) {
    const buffer = device.createBuffer({ label: 'constants', size: ringSize, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
    const groupFor = kind => device.createBindGroup({
      layout: constantsLayout(kind).layout,
      entries: [{ binding: 0, resource: { buffer, size: constantsSize } }],
    });
    ring.segments.push({ buffer, bytes: new Uint8Array(ringSize), render: groupFor('render'), compute: groupFor('compute') });
  }

  const offset = ring.used;
  ring.used += constantsSize;
  return { segment: ring.segments[ring.segment], offset };
}

function writeRing() {
  for (let index = 0; index <= ring.segment && index < ring.segments.length; index++) {
    const used = index === ring.segment ? ring.used : ringSize;
    if (used > 0) {
      device.queue.writeBuffer(ring.segments[index].buffer, 0, ring.segments[index].bytes, 0, used);
    }
  }

  ring.segment = 0;
  ring.used = 0;
}

// The group set for a group the pipeline's WGSL declares. The C# side sets one for each group its layouts name, so a
// missing one means the two disagree.
function groupAt(pipeline, set, group) {
  const made = groups.get(set[group]);
  if (!made) {
    throw new Error(`${pipeline.name} reads group ${group}, but no group was set there before it drew.`);
  }

  return made;
}

// The pipeline for the layouts of the groups set now, made the first time they are.
function variant(pipeline, set) {
  const chosen = [];
  for (let group = 0; group <= pipeline.lastGroup; group++) {
    if (group === constantsGroup && pipeline.constants) {
      chosen.push(constantsLayout(pipeline.kind));
    } else if (pipeline.byGroup.has(group)) {
      chosen.push(groupAt(pipeline, set, group).layout);
    } else {
      chosen.push(empty().layout);
    }
  }

  const key = chosen.map(layout => layout.key).join('|');
  let made = pipeline.variants.get(key);
  if (!made) {
    let layout = pipelineLayouts.get(key);
    if (!layout) {
      layout = device.createPipelineLayout({ bindGroupLayouts: chosen.map(chosenLayout => chosenLayout.layout) });
      pipelineLayouts.set(key, layout);
    }

    made = pipeline.kind === 'render' ? renderPipeline(pipeline, layout) : device.createComputePipeline({
      label: pipeline.name,
      layout,
      compute: { module: pipeline.stages[0].module, entryPoint: 'main' },
    });
    pipeline.variants.set(key, made);
  }

  return made;
}

// The override constants a shader declares, from the pipeline's values, where value i is for @id(i).
function overridesFor(shader, values) {
  const constants = {};
  values.forEach((value, id) => {
    if (shader.overrides.has(id)) {
      constants[id] = value;
    }
  });
  return constants;
}

// The fragment stage of a pipeline that draws depth alone into a pass with colour targets. Vulkan lets such a pipeline
// have no fragment shader; WebGPU only matches it to the pass when it names the targets, which needs a fragment stage.
// Its targets write nothing, so it needs no outputs either.
let silentFragment = null;

function renderPipeline(pipeline, layout) {
  const description = pipeline.description;
  const [vertex, shaded] = pipeline.stages;
  let fragment = shaded;
  if (!fragment && description.targets.length > 0) {
    silentFragment ??= { module: device.createShaderModule({ label: 'depth only', code: '@fragment fn main() {}' }), overrides: new Set() };
    fragment = silentFragment;
  }

  const blendOf = blend => blend && {
    color: { srcFactor: blend[0], dstFactor: blend[1], operation: 'add' },
    alpha: { srcFactor: blend[2], dstFactor: blend[3], operation: 'add' },
  };
  return device.createRenderPipeline({
    label: pipeline.name,
    layout,
    vertex: {
      module: vertex.module,
      entryPoint: 'main',
      constants: overridesFor(vertex, description.overrides),
      buffers: description.buffers.map(buffer => ({
        arrayStride: buffer.stride,
        stepMode: buffer.instance ? 'instance' : 'vertex',
        attributes: buffer.attributes.map(attribute => ({ shaderLocation: attribute.location, format: attribute.format, offset: attribute.offset })),
      })),
    },
    fragment: fragment && {
      module: fragment.module,
      entryPoint: 'main',
      constants: overridesFor(fragment, description.overrides),
      targets: description.targets.map(target => ({ format: target.format, writeMask: target.writeMask, blend: blendOf(target.blend) })),
    },
    primitive: { topology: 'triangle-list', frontFace: 'ccw', cullMode: description.cull },
    depthStencil: description.depth && {
      format: description.depth.format,
      depthCompare: description.depth.compare,
      depthWriteEnabled: description.depth.write,
    },
  });
}

function useCanvas(view) {
  canvasView = view;
}

function configure(width, height) {
  if (canvas.width !== width || canvas.height !== height) {
    canvas.width = width;
    canvas.height = height;
  }

  if (!configured) {
    context.configure({
      device,
      format: 'bgra8unorm',
      viewFormats: ['bgra8unorm-srgb'],
      usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.COPY_SRC,
      alphaMode: 'opaque',
    });
    configured = true;
  }
}

// One run of command words, into one encoder, submitted at its end.
class Player {
  constructor() {
    this.encoder = device.createCommandEncoder();
    this.pass = null;
    this.kind = null;
    this.canvasTexture = null;
    this.canvasTextureView = null;
    this.constants = new Uint8Array(constantsSize);
    this.constantsChanged = true;
    this.set = [0, 0, 0, 0];
    this.reset();
  }

  // A pass starts with nothing set on it. The pipeline and groups asked for carry over, as they do on Vulkan.
  reset() {
    this.changed = true;
    this.chosen = null;
    this.bound = [null, null, null, null];
    this.constantsBound = false;
  }

  viewOf(id) {
    if (id !== canvasView) {
      return views.get(id).view;
    }

    if (!this.canvasTextureView) {
      this.canvasTexture = context.getCurrentTexture();
      this.canvasTextureView = this.canvasTexture.createView({ format: 'bgra8unorm-srgb' });
    }

    return this.canvasTextureView;
  }

  beginRender(words, at) {
    const count = words[at + 1];
    const colorAttachments = [];
    for (let index = 0; index < count; index++) {
      const color = at + 2 + index * 6;
      colorAttachments.push({
        view: this.viewOf(words[color]),
        loadOp: loadOps[words[color + 1]],
        storeOp: 'store',
        clearValue: [asFloat(words[color + 2]), asFloat(words[color + 3]), asFloat(words[color + 4]), asFloat(words[color + 5])],
      });
    }

    const depth = at + 2 + count * 6;
    let depthStencilAttachment;
    if (words[depth] !== 0) {
      depthStencilAttachment = words[depth + 3] !== 0
        ? { view: this.viewOf(words[depth]), depthReadOnly: true }
        : { view: this.viewOf(words[depth]), depthLoadOp: loadOps[words[depth + 1]], depthStoreOp: 'store', depthClearValue: asFloat(words[depth + 2]) };
    }

    this.pass = this.encoder.beginRenderPass({ colorAttachments, depthStencilAttachment });
    this.kind = 'render';
    this.reset();
  }

  // Sets the pipeline for the groups set now, those groups, and the constants, before a draw or dispatch. Most draws
  // change neither the pipeline nor its groups since the last, only the constants, so they skip picking the variant.
  prepare() {
    if (!this.changed) {
      if (this.prepared.constants) {
        this.bindConstants(this.prepared.kind);
      }

      return;
    }

    const pipeline = pipelines.get(this.pipeline);
    this.prepared = pipeline;
    this.changed = false;
    const made = variant(pipeline, this.set);
    if (made !== this.chosen) {
      this.pass.setPipeline(made);
      this.chosen = made;
      this.bound = [null, null, null, null];
      this.constantsBound = false;
    }

    for (let group = 0; group <= pipeline.lastGroup; group++) {
      if (group === constantsGroup && pipeline.constants) {
        this.bindConstants(pipeline.kind);
        continue;
      }

      const bindGroup = pipeline.byGroup.has(group) ? groupAt(pipeline, this.set, group).bindGroup : empty().bindGroup;
      if (this.bound[group] !== bindGroup) {
        this.pass.setBindGroup(group, bindGroup);
        this.bound[group] = bindGroup;
      }
    }
  }

  // The constants go in a new slot of the ring only when they changed; a new pipeline sets the slot they are in again.
  bindConstants(kind) {
    if (!this.constantsChanged && this.constantsBound && this.slotKind === kind) {
      return;
    }

    if (this.constantsChanged || !this.slot) {
      this.slot = constantsSlot();
      this.slot.segment.bytes.set(this.constants, this.slot.offset);
    }

    this.pass.setBindGroup(constantsGroup, this.slot.segment[kind], [this.slot.offset]);
    this.bound[constantsGroup] = null;
    this.slotKind = kind;
    this.constantsChanged = false;
    this.constantsBound = true;
  }

  setConstants(words, at) {
    const offset = words[at + 1];
    const count = words[at + 2];
    const bytes = new Uint8Array(words.buffer, words.byteOffset + (at + 3) * 4, count);
    this.constants.set(bytes.subarray(0, Math.min(count, constantsSize - offset)), offset);
    this.constantsChanged = true;
  }

  step(words, at) {
    const command = words[at];
    switch (command) {
      case Command.BeginRenderPass:
        this.beginRender(words, at);
        return 2 + words[at + 1] * 6 + 4;
      case Command.BeginComputePass:
        this.pass = this.encoder.beginComputePass();
        this.kind = 'compute';
        this.reset();
        return 1;
      case Command.EndPass:
        this.pass.end();
        this.pass = null;
        return 1;
      case Command.SetPipeline:
        if (this.pipeline !== words[at + 1]) {
          this.pipeline = words[at + 1];
          this.changed = true;
        }

        return 2;
      case Command.SetBindGroup:
        if (this.set[words[at + 1]] !== words[at + 2]) {
          this.set[words[at + 1]] = words[at + 2];
          this.changed = true;
        }

        return 3;
      case Command.SetVertexBuffer:
        this.pass.setVertexBuffer(words[at + 1], buffers.get(words[at + 2]).buffer, words[at + 3]);
        return 4;
      case Command.SetIndexBuffer:
        this.pass.setIndexBuffer(buffers.get(words[at + 1]).buffer, 'uint32', words[at + 2]);
        return 3;
      case Command.SetViewport:
        this.pass.setViewport(asFloat(words[at + 1]), asFloat(words[at + 2]), asFloat(words[at + 3]), asFloat(words[at + 4]), 0, 1);
        return 5;
      case Command.SetScissor:
        this.pass.setScissorRect(words[at + 1], words[at + 2], words[at + 3], words[at + 4]);
        return 5;
      case Command.SetConstants:
        this.setConstants(words, at);
        return 3 + Math.floor((words[at + 2] + 3) / 4);
      case Command.Draw:
        this.prepare();
        this.pass.draw(words[at + 1], words[at + 2], words[at + 3], words[at + 4]);
        return 5;
      case Command.DrawIndexed:
        this.prepare();
        this.pass.drawIndexed(words[at + 1], words[at + 2], words[at + 3], words[at + 4], words[at + 5]);
        return 6;
      case Command.DrawIndirect:
        this.prepare();
        this.pass.drawIndirect(buffers.get(words[at + 1]).buffer, words[at + 2]);
        return 3;
      case Command.DrawIndexedIndirect:
        this.prepare();
        this.pass.drawIndexedIndirect(buffers.get(words[at + 1]).buffer, words[at + 2]);
        return 3;
      case Command.Dispatch:
        this.prepare();
        this.pass.dispatchWorkgroups(words[at + 1], words[at + 2], words[at + 3]);
        return 4;
      case Command.ClearBuffer:
        this.encoder.clearBuffer(buffers.get(words[at + 1]).buffer, words[at + 2], words[at + 3]);
        return 4;
      case Command.CopyBuffer:
        this.encoder.copyBufferToBuffer(buffers.get(words[at + 1]).buffer, words[at + 2], buffers.get(words[at + 3]).buffer, words[at + 4], words[at + 5]);
        return 6;
      case Command.WriteTimestamp:
        // The page doesn't ask for timestamp-query, so the device makes no query sets to write.
        return 3;
      case Command.CopyTextureToBuffer:
        this.copyTextureToBuffer(words, at);
        return 12;
      case Command.CopyTextureToTexture:
        this.copyTextureToTexture(words, at);
        return 14;
      default:
        throw new Error(`There is no command ${command} at word ${at}.`);
    }
  }

  copyTextureToBuffer(words, at) {
    const [texture, mipLevel, x, y, width, height, z, layers, buffer, offset, bytesPerRow] = words.subarray(at + 1, at + 12);
    this.encoder.copyTextureToBuffer(
      { texture: textures.get(texture).texture, mipLevel, origin: { x, y, z } },
      { buffer: buffers.get(buffer).buffer, offset, bytesPerRow, rowsPerImage: height },
      { width, height, depthOrArrayLayers: layers });
  }

  copyTextureToTexture(words, at) {
    const [source, mip, x, y, width, height, z, layers, destination, toMip, toX, toY, toZ] = words.subarray(at + 1, at + 14);
    this.encoder.copyTextureToTexture(
      { texture: textures.get(source).texture, mipLevel: mip, origin: { x, y, z } },
      { texture: textures.get(destination).texture, mipLevel: toMip, origin: { x: toX, y: toY, z: toZ } },
      { width, height, depthOrArrayLayers: layers });
  }

  // Copies the canvas into a buffer for a capture, rows 256 bytes apart as WebGPU asks.
  copyCanvas() {
    const width = canvas.width;
    const height = canvas.height;
    const bytesPerRow = Math.ceil((width * 4) / 256) * 256;
    const buffer = device.createBuffer({ size: bytesPerRow * height, usage: GPUBufferUsage.MAP_READ | GPUBufferUsage.COPY_DST });
    const texture = this.canvasTexture ?? context.getCurrentTexture();
    this.encoder.copyTextureToBuffer({ texture }, { buffer, bytesPerRow }, { width, height });
    const capture = { pixels: null };
    captures.push(capture);
    return () => buffer.mapAsync(GPUMapMode.READ).then(() => {
      capture.pixels = repack(new Uint8Array(buffer.getMappedRange()), width, height, bytesPerRow);
      buffer.destroy();
    });
  }
}

// Rows back to back, BGRA swapped to RGBA, every pixel opaque, as FrameCapture holds them.
function repack(mapped, width, height, bytesPerRow) {
  const pixels = new Uint8Array(width * height * 4);
  for (let row = 0; row < height; row++) {
    const from = row * bytesPerRow;
    const to = row * width * 4;
    for (let x = 0; x < width * 4; x += 4) {
      pixels[to + x] = mapped[from + x + 2];
      pixels[to + x + 1] = mapped[from + x + 1];
      pixels[to + x + 2] = mapped[from + x];
      pixels[to + x + 3] = 255;
    }
  }

  return pixels;
}

// Plays a run of words into one encoder and submits it, with the constants it wrote ahead of it.
function run(wordsView, capture) {
  const words = new Int32Array(wordsView.slice());
  const player = new Player();
  let at = 0;
  while (at < words.length) {
    at += player.step(words, at);
  }

  const reads = [];
  for (const made of buffers.values()) {
    if (made.state === 'asked') {
      player.encoder.copyBufferToBuffer(made.buffer, 0, made.staging, 0, made.size);
      made.state = 'mapping';
      reads.push(made);
    }
  }

  const mapCapture = capture ? player.copyCanvas() : null;
  writeRing();
  device.queue.submit([player.encoder.finish()]);
  for (const made of reads) {
    made.staging.mapAsync(GPUMapMode.READ).then(() => {
      made.bytes = new Uint8Array(made.staging.getMappedRange()).slice();
      made.staging.unmap();
      made.state = 'ready';
    });
  }

  mapCapture?.();
}

function takeCapture(view) {
  if (captures.length === 0 || captures[0].pixels === null) {
    return false;
  }

  view.set(captures.shift().pixels);
  return true;
}
