import { createGpu } from "./webgpu.js";

export async function start(runtime, canvas) {
    const ctx = canvas.getContext("2d");
    const glyphs = document.createElement("canvas").getContext("2d", { willReadFrequently: true });
    const exports = await runtime.getAssemblyExports("Gpx.Platform.Web.dll");
    const { WebWindow: win, WebPlatform: app } = exports.Gpx.Platform.Web;
    const gpu = new URLSearchParams(location.search).get("renderer") === "software"
        ? { available: () => false } : await createGpu(runtime, ctx, () => win.DeviceLost());
    const controller = new AbortController();
    const options = { signal: controller.signal };
    const editor = document.createElement("textarea");
    editor.tabIndex = -1;
    editor.autocomplete = "off";
    editor.autocapitalize = "none";
    editor.spellcheck = false;
    editor.setAttribute("aria-label", "Gpx text input");
    editor.style.cssText = "position:fixed;opacity:0;pointer-events:none;width:1px;height:1px;font-size:16px;padding:0;border:0";
    canvas.after(editor);
    editor.hidden = true;
    const tree = document.createElement("div");
    tree.id = "gpx-tree";
    canvas.setAttribute("role", "application");
    canvas.setAttribute("aria-owns", tree.id);
    tree.style.cssText = "position:fixed;inset:0;pointer-events:none;opacity:0;overflow:hidden";
    canvas.after(tree);
    let elements = new Map(), nextId = 0;
    function mirrorTree(json) {
        const nodes = JSON.parse(json);
        const next = new Map();
        const order = new Map();
        let focused;
        for (const node of nodes) {
            const el = elements.get(node.id) ?? document.createElement("div");
            if (!el.id) el.id = "gpx-node-" + ++nextId;
            if (node.focused && node.role !== "textbox") focused = el.id;
            next.set(node.id, el);
            const parent = node.parent < 0 ? tree : next.get(nodes[node.parent].id);
            const after = order.get(parent);
            const before = after ? after.nextSibling : parent.firstChild;
            if (el !== before) parent.insertBefore(el, before);
            order.set(parent, el);
            el.style.cssText = `position:fixed;left:${node.x}px;top:${node.y}px;width:${node.w}px;height:${node.h}px`;
            for (const attr of el.getAttributeNames())
                if (attr.startsWith("aria-") || attr === "role") el.removeAttribute(attr);
            if (node.role) {
                el.setAttribute("role", node.role);
                if (node.label) el.setAttribute("aria-label", node.label);
                for (const [key, value] of Object.entries(node.aria)) el.setAttribute("aria-" + key, value);
                if (node.role === "textbox" && node.focused) {
                    editor.setAttribute("aria-label", node.label || node.aria.placeholder || "Gpx text input");
                    el.setAttribute("aria-hidden", "true");
                }
            } else if (el.textContent !== node.label) el.textContent = node.label;
            el.onclick = e => {
                e.stopPropagation();
                win.AccessibleAction(node.id, false);
            };
            el.onfocus = () => win.AccessibleAction(node.id, true);
        }
        for (const [id, el] of elements) if (!next.has(id)) el.remove();
        if (focused) canvas.setAttribute("aria-activedescendant", focused);
        else canvas.removeAttribute("aria-activedescendant");
        elements = next;
    }
    let field = 0, composing = 0;
    const ownsFocus = () => document.activeElement === canvas || document.activeElement === editor;
    const active = () => document.hasFocus() && ownsFocus();
    const focus = () => (field ? editor : canvas).focus({ preventScroll: true });
    const viewport = () => {
        const rect = canvas.getBoundingClientRect();
        return [Math.max(1, rect.width), Math.max(1, rect.height), devicePixelRatio, Number(active())];
    };

    runtime.setModuleImports("gpx", {
        viewport, mirrorTree, gpu,
        post: action => setTimeout(action, 0),
        cursor: style => canvas.style.cursor = style,
        focus,
        syncEditor(id, x, y, secure) {
            const rect = canvas.getBoundingClientRect();
            editor.style.left = rect.left + x + "px";
            editor.style.top = rect.top + y + "px";
            editor.style.webkitTextSecurity = secure ? "disc" : "none";
            if (field === id) return;
            const restoreFocus = ownsFocus();
            field = id;
            editor.hidden = !id;
            editor.value = "";
            if (restoreFocus) queueMicrotask(focus);
        },
        readText: async () => navigator.clipboard.readText(),
        writeText: async text => {
            try { await navigator.clipboard.writeText(text); }
            catch (error) { console.warn("Clipboard write refused", error); }
        },
        title: text => {
            document.title = text;
            canvas.setAttribute("aria-label", text);
        },
        schedule: () => requestAnimationFrame(() => win.Frame()),
        present(address, width, height) {
            if (canvas.width !== width) canvas.width = width;
            if (canvas.height !== height) canvas.height = height;
            const rgba = new Uint8ClampedArray(runtime.localHeapViewU8().buffer, address >>> 0, width * height * 4);
            ctx.putImageData(new ImageData(rgba, width, height), 0, 0);
            canvas.dataset.renderer = "software";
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
            focus();
            canvas.setPointerCapture(e.pointerId);
            clicks = last && last.button === e.button && e.timeStamp - last.timeStamp < 500 &&
                Math.hypot(last.clientX - e.clientX, last.clientY - e.clientY) < 5 ? clicks + 1 : 1;
            last = e;
        }
        win.Pointer(e.type, e.clientX - rect.left, e.clientY - rect.top, e.button, e.buttons, flags(e), clicks);
    }
    for (const type of ["pointerdown", "pointerup", "pointermove", "pointerleave", "pointercancel"])
        canvas.addEventListener(type, pointer, options);
    canvas.addEventListener("wheel", e => {
        if (e.ctrlKey) return; // Browser zoom.
        const rect = canvas.getBoundingClientRect();
        if (win.Wheel(e.clientX - rect.left, e.clientY - rect.top, e.deltaX, e.deltaY, e.deltaMode, flags(e)))
            e.preventDefault();
    }, { ...options, passive: false });

    for (const target of [canvas, editor]) {
        for (const type of ["keydown", "keyup"]) target.addEventListener(type, e => {
            if (e.isComposing || composing || e.key === "Process" || e.key === "Dead") return;
            // Let the browser provide clipboardData before dispatching Gpx's synchronous bindings.
            if (field && (e.ctrlKey || e.metaKey) && !e.shiftKey && !e.altKey &&
                ["c", "v", "x"].includes(e.key.toLowerCase())) return;
            if (win.Key(e.key, flags(e), type === "keydown", e.repeat)) e.preventDefault();
        }, options);
    }
    for (const [type, key] of [["copy", "c"], ["cut", "x"], ["paste", "v"]])
        editor.addEventListener(type, e => {
            if (!field || !e.clipboardData) return;
            e.preventDefault();
            const text = app.Clipboard(key, type === "paste" ? e.clipboardData.getData("text/plain") : null);
            if (type !== "paste" && text !== null) e.clipboardData.setData("text/plain", text);
        }, options);

    editor.addEventListener("compositionstart", () => { composing = field; }, options);
    editor.addEventListener("compositionupdate", e => {
        if (composing) win.Edit(composing, "mark", e.data);
    }, options);
    editor.addEventListener("compositionend", e => {
        if (composing) win.Edit(composing, "commit", e.data);
        composing = 0;
        editor.value = "";
    }, options);
    editor.addEventListener("beforeinput", e => {
        if (composing || e.isComposing) return;
        const key = { deleteContentBackward: "Backspace", deleteContentForward: "Delete",
            insertParagraph: "Enter", insertLineBreak: "Enter" }[e.inputType];
        if (key && win.Key(key, 0, true, false)) e.preventDefault();
    }, options);
    editor.addEventListener("input", e => {
        if (composing || e.isComposing) return;
        if (field && editor.value && e.inputType !== "insertFromComposition")
            win.Edit(field, "insert", editor.value);
        editor.value = "";
    }, options);
    for (const target of [window, canvas, editor])
        for (const type of ["focus", "blur"]) target.addEventListener(type, () => queueMicrotask(() => win.Focus(active())), options);
    window.addEventListener("pagehide", e => {
        if (e.persisted) return;
        controller.abort();
        observer.disconnect();
        editor.remove();
        tree.remove();
        app.Stop();
    }, options);
}
