// The page keeps its 2D context for synchronous captures and fallback. The offscreen
// WebGPU canvas is copied by the browser without reading the framebuffer into WASM.
export async function createGpu(runtime, ctx, onLoss) {
    const unavailable = { available: () => false };
    if (!navigator.gpu || !globalThis.OffscreenCanvas) return unavailable;
    let device;
    try {
        const adapter = await navigator.gpu.requestAdapter();
        if (!adapter) return unavailable;
        device = await adapter.requestDevice();
        const response = await fetch(new URL("./gpx.wgsl.txt", import.meta.url));
        if (!response.ok) throw new Error("Cannot load gpx.wgsl");
        const module = device.createShaderModule({ code: await response.text() });
        const format = navigator.gpu.getPreferredCanvasFormat();
        const target = new OffscreenCanvas(1, 1);
        const context = target.getContext("webgpu");
        context.configure({ device, format, alphaMode: "premultiplied" });

        // The indices are storage binding numbers, shared with WebGpu.Upload.
        const names = [null, "shadow", "quad", "underline", "mono", "poly", "surface", "path", "inset_shadow", "path_cov"];
        const pipelines = await Promise.all(names.map(name => {
            if (!name) return null;
            const coverage = name === "path_cov";
            const blend = { srcFactor: "one", dstFactor: coverage ? "one" : "one-minus-src-alpha" };
            return device.createRenderPipelineAsync({
                label: name, layout: "auto",
                vertex: { module, entryPoint: "vs_" + name },
                fragment: { module, entryPoint: "fs_" + name, targets: [{
                    format: coverage ? "r16float" : format, blend: { color: blend, alpha: blend },
                }] },
                primitive: { topology: coverage ? "triangle-list" : "triangle-strip" },
                multisample: { count: coverage ? 4 : 1 },
            });
        }));
        return renderer(runtime, ctx, target, context, device, pipelines, onLoss);
    } catch (error) {
        device?.destroy();
        console.warn("WebGPU unavailable, using Gpx software rendering", error);
        return unavailable;
    }
}

function renderer(runtime, ctx, target, context, device, pipelines, onLoss) {
    const queue = device.queue;
    const sampler = device.createSampler({ minFilter: "linear", magFilter: "linear" });
    const uniform = () => device.createBuffer({ size: 16, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
    const viewport = uniform(), pathViewport = uniform();
    const buffers = [], groups = [];
    const images = new Map();
    const used = new Set();
    let encoder, pass, coverage, coverageGroup, live = true;
    const disable = reason => {
        if (!live) return;
        live = false;
        console.warn("WebGPU stopped, using Gpx software rendering", reason);
        device.destroy();
        queueMicrotask(onLoss);
    };
    device.lost.then(info => disable(info.message));
    device.addEventListener("uncapturederror", event => disable(event.error.message));

    function group(binding) {
        if (groups[binding]) return groups[binding];
        const entries = [
            { binding: 0, resource: { buffer: binding === 9 ? pathViewport : viewport } },
            { binding, resource: { buffer: buffers[binding] } },
        ];
        if (binding === 9) entries.push({ binding: 7, resource: { buffer: buffers[7] } });
        return groups[binding] = device.createBindGroup({ layout: pipelines[binding].getBindGroupLayout(0), entries });
    }

    function image(binding, page, width, height) {
        const key = binding + ":" + page;
        let item = images.get(key);
        if (!item || item.texture.width !== width || item.texture.height !== height) {
            item?.texture.destroy();
            const texture = device.createTexture({
                size: [width, height], format: binding === 4 ? "r8unorm" : binding === 5 ? "bgra8unorm" : "rgba8unorm",
                usage: GPUTextureUsage.COPY_DST | GPUTextureUsage.TEXTURE_BINDING,
            });
            const bind = device.createBindGroup({ layout: pipelines[binding].getBindGroupLayout(1),
                entries: [{ binding: 0, resource: texture.createView() }, { binding: 1, resource: sampler }] });
            item = { texture, bind };
            images.set(key, item);
        }
        return item;
    }

    function draw(binding, start, count, page) {
        pass.setPipeline(pipelines[binding]);
        pass.setBindGroup(0, group(binding));
        if (binding >= 4 && binding <= 6) {
            const key = binding + ":" + page;
            used.add(key);
            pass.setBindGroup(1, images.get(key).bind);
        } else if (binding === 7) pass.setBindGroup(1, coverageGroup);
        pass.draw(4, count, 0, start);
    }

    return {
        available: () => live,
        disable,
        buffer(binding, address, bytes) {
            if (!buffers[binding] || buffers[binding].size < bytes) {
                buffers[binding]?.destroy();
                buffers[binding] = device.createBuffer({ size: Math.max(bytes, 4096),
                    usage: GPUBufferUsage.STORAGE | GPUBufferUsage.COPY_DST });
                groups[binding] = null;
                if (binding === 7) groups[9] = null;
            }
            queue.writeBuffer(buffers[binding], 0, runtime.localHeapViewU8(), address >>> 0, bytes);
        },
        tile(binding, page, size, x, y, w, h, address) {
            const { texture } = image(binding, page, size, size);
            queue.writeTexture({ texture, origin: [x, y] }, runtime.localHeapViewU8(),
                { offset: address >>> 0, bytesPerRow: w * (binding === 4 ? 1 : 4) }, [w, h]);
        },
        beginPaths(width, height) {
            if (!coverage || coverage.width !== width || coverage.height < height) {
                coverage?.destroy();
                coverage = device.createTexture({
                    size: [width, height], format: "r16float", sampleCount: 4,
                    usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.TEXTURE_BINDING,
                });
                coverageGroup = device.createBindGroup({ layout: pipelines[7].getBindGroupLayout(1),
                    entries: [{ binding: 2, resource: coverage.createView() }] });
            }
            queue.writeBuffer(pathViewport, 0, new Float32Array([coverage.width, coverage.height, 0, 0]));
            encoder = device.createCommandEncoder();
            pass = encoder.beginRenderPass({ colorAttachments: [
                { view: coverage.createView(), loadOp: "clear", clearValue: [0, 0, 0, 0], storeOp: "store" },
            ] });
            pass.setPipeline(pipelines[9]);
            pass.setBindGroup(0, group(9));
        },
        path(index, start, count, x, y, w, h) {
            pass.setScissorRect(x, y, w, h);
            pass.draw(count, 1, start, index);
        },
        begin(width, height, r, g, b, a) {
            if (pass) pass.end();
            if (target.width !== width) target.width = ctx.canvas.width = width;
            if (target.height !== height) target.height = ctx.canvas.height = height;
            queue.writeBuffer(viewport, 0, new Float32Array([width, height, 0, 0]));
            encoder ??= device.createCommandEncoder();
            pass = encoder.beginRenderPass({ colorAttachments: [
                { view: context.getCurrentTexture().createView(), loadOp: "clear",
                    clearValue: [r * a, g * a, b * a, a], storeOp: "store" },
            ] });
        },
        batch: draw,
        surface(index, width, height, address) {
            const { texture } = image(6, index, width, height);
            queue.writeTexture({ texture }, runtime.localHeapViewU8(),
                { offset: address >>> 0, bytesPerRow: width * 4 }, [width, height]);
            draw(6, index, 1, index);
        },
        end() {
            pass.end();
            queue.submit([encoder.finish()]);
            pass = encoder = null;
            ctx.globalCompositeOperation = "copy";
            ctx.drawImage(target, 0, 0);
            ctx.canvas.dataset.renderer = "webgpu";
            for (const [key, item] of images) if (!used.has(key)) {
                item.texture.destroy();
                images.delete(key);
            }
            used.clear();
        },
        readback: () => new Uint8Array(ctx.getImageData(0, 0, target.width, target.height).data.buffer),
    };
}
