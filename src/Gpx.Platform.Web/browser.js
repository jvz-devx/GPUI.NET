export async function start(runtime, canvas) {
    const ctx = canvas.getContext("2d");
    const glyphs = document.createElement("canvas").getContext("2d", { willReadFrequently: true });
    const exports = await runtime.getAssemblyExports("Gpx.Platform.Web.dll");
    const { WebWindow: win, WebPlatform: app } = exports.Gpx.Platform.Web;
    const controller = new AbortController();
    const options = { signal: controller.signal };
    const active = () => document.hasFocus() && document.activeElement === canvas;
    const viewport = () => {
        const rect = canvas.getBoundingClientRect();
        return [Math.max(1, rect.width), Math.max(1, rect.height), devicePixelRatio, Number(active())];
    };

    runtime.setModuleImports("gpx", {
        viewport,
        post: action => setTimeout(action, 0),
        cursor: style => canvas.style.cursor = style,
        focus: () => canvas.focus({ preventScroll: true }),
        title: text => document.title = text,
        schedule: () => requestAnimationFrame(() => win.Frame()),
        present(address, width, height) {
            if (canvas.width !== width) canvas.width = width;
            if (canvas.height !== height) canvas.height = height;
            const rgba = new Uint8ClampedArray(runtime.localHeapViewU8().buffer, address >>> 0, width * height * 4);
            ctx.putImageData(new ImageData(rgba, width, height), 0, 0);
        },
        measure(css, text) {
            glyphs.font = css;
            const m = glyphs.measureText(text);
            return [m.width, m.actualBoundingBoxLeft, m.actualBoundingBoxRight, m.actualBoundingBoxAscent,
                m.actualBoundingBoxDescent, m.fontBoundingBoxAscent, m.fontBoundingBoxDescent];
        },
        raster(css, text, width, height, x, y, emoji) {
            glyphs.canvas.width = width;
            glyphs.canvas.height = height;
            glyphs.font = css;
            glyphs.fillText(text, x, y);
            const src = glyphs.getImageData(0, 0, width, height).data;
            const out = new Uint8Array(emoji ? src.length : width * height);
            for (let i = 0; i < src.length; i += 4) {
                const alpha = src[i + 3];
                if (!emoji) out[i / 4] = alpha;
                else {
                    out[i] = Math.round(src[i + 2] * alpha / 255);
                    out[i + 1] = Math.round(src[i + 1] * alpha / 255);
                    out[i + 2] = Math.round(src[i] * alpha / 255);
                    out[i + 3] = alpha;
                }
            }
            return out;
        },
    });

    await runtime.runMain();
    const resize = () => {
        const [width, height, scale] = viewport();
        win.ResizeCanvas(width, height, scale);
    };
    const observer = new ResizeObserver(resize);
    observer.observe(canvas);
    function watchDpi() {
        matchMedia(`(resolution: ${devicePixelRatio}dppx)`).addEventListener("change", () => {
            resize();
            watchDpi();
        }, { ...options, once: true });
    }
    watchDpi();
    const flags = e => +e.ctrlKey | (+e.altKey << 1) | (+e.shiftKey << 2) | (+e.metaKey << 3);
    let clicks = 0, last;
    function pointer(e) {
        if (!e.isPrimary) return;
        const rect = canvas.getBoundingClientRect();
        if (e.type === "pointerdown") {
            canvas.focus({ preventScroll: true });
            canvas.setPointerCapture(e.pointerId);
            clicks = last && last.button === e.button && e.timeStamp - last.timeStamp < 500 &&
                Math.hypot(last.clientX - e.clientX, last.clientY - e.clientY) < 5 ? clicks + 1 : 1;
            last = e;
        }
        win.Pointer(e.type, e.clientX - rect.left, e.clientY - rect.top, e.button, e.buttons, flags(e), clicks);
    }
    for (const type of ["pointerdown", "pointerup", "pointermove", "pointerleave", "pointercancel"])
        canvas.addEventListener(type, pointer, options);
    for (const type of ["keydown", "keyup"])
        canvas.addEventListener(type, e => {
            if (!e.isComposing && win.Key(e.key, flags(e), type === "keydown", e.repeat)) e.preventDefault();
        }, options);
    for (const target of [window, canvas])
        for (const type of ["focus", "blur"]) target.addEventListener(type, () => win.Focus(active()), options);
    window.addEventListener("pagehide", e => {
        if (e.persisted) return;
        controller.abort();
        observer.disconnect();
        app.Stop();
    }, options);
}
