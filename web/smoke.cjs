// Offline test of the actual static output. Playwright fulfills every request from disk.
const { chromium } = require("playwright");
const assert = require("node:assert/strict");
const path = require("node:path");
const gpu = process.env.GPX_WEBGPU;
const renderer = gpu ? "webgpu" : "software";

async function smoke(browser) {
    const site = path.resolve(process.argv[2]);
    const page = await browser.newPage({ viewport: { width: 400, height: 300 }, deviceScaleFactor: 1.5 });
    const errors = [];
    page.on("pageerror", e => { console.error(e); errors.push(e); });
    page.on("console", msg => {
        if (msg.type() === "warning" && msg.text().startsWith("WebGPU")) console.warn(msg.text());
        if (msg.type() === "error") { console.error(msg.text()); errors.push(msg.text()); }
    });
    await page.route("**/*", route => {
        const url = new URL(route.request().url());
        const file = path.resolve(site, "." + url.pathname);
        if (url.origin !== "http://localhost" || !file.startsWith(site + path.sep)) return route.abort();
        return route.fulfill({ path: file });
    });
    if (gpu) await page.addInitScript(() => {
        const request = GPUAdapter.prototype.requestDevice;
        GPUAdapter.prototype.requestDevice = async function (...args) {
            const device = await request.apply(this, args);
            window.loseDevice = () => device.destroy();
            return device;
        };
    });
    const open = async example => {
        await page.goto("http://localhost/index.html?renderer=" + renderer + (example ? "&example=" + example : ""));
        await page.waitForFunction(() => document.querySelector("canvas").width !== 300, null, { timeout: 10000 });
        assert.equal(await page.locator("canvas").getAttribute("data-renderer"), renderer);
    };
    await open("Counter");
    await page.waitForFunction(() => document.querySelector("canvas").width === 600, null, { timeout: 8000 });
    const canvas = page.locator("canvas");
    const count = () => canvas.evaluate(c => {
        const pixels = c.getContext("2d").getImageData(260, 100, 80, 95).data;
        return Array.from(pixels.filter((v, i) => i % 4 === 0 && v > 100));
    });
    const zero = await count();
    assert.ok(zero.length > 10, "count glyph was not painted");
    const settle = () => page.evaluate(() => new Promise(resolve =>
        requestAnimationFrame(() => requestAnimationFrame(() => resolve()))));
    await page.mouse.click(224, 153);
    await settle();
    const one = await count();
    assert.notDeepEqual(one, zero, "click did not change count");
    await page.keyboard.press("ArrowDown");
    await settle();
    assert.deepEqual(await count(), zero, "ArrowDown did not undo click");
    await page.keyboard.press("ArrowUp");
    await settle();
    assert.deepEqual(await count(), one, "ArrowUp did not increment");
    await page.setViewportSize({ width: 500, height: 320 });
    await page.waitForFunction(() => document.querySelector("canvas").width === 750);
    if (gpu) {
        await page.evaluate(() => window.loseDevice());
        await page.waitForFunction(() => document.querySelector("canvas").dataset.renderer === "software", null, { timeout: 5000 });
        await page.keyboard.press("ArrowDown");
        await page.getByText("0", { exact: true }).waitFor({ timeout: 5000 });
        console.log("PASS device loss: software redraw and keyboard input preserved");
    }
    assert.deepEqual(errors, []);
    console.log("PASS Counter: glyphs, pointer, arrows, 1.5x DPR and resize");

    await page.setViewportSize({ width: 480, height: 190 });
    await open("Text");
    await page.waitForFunction(() => document.activeElement.tagName === "TEXTAREA", null, { timeout: 8000 });
    const clipboard = (type, text = "") => page.evaluate(([type, text]) => {
        const data = new DataTransfer();
        if (text) data.setData("text/plain", text);
        document.activeElement.dispatchEvent(new ClipboardEvent(type, { clipboardData: data, cancelable: true }));
        return data.getData("text/plain");
    }, [type, text]);
    const selected = async () => {
        await page.keyboard.press("Control+a");
        return clipboard("copy");
    };
    await page.keyboard.type("Hello!");
    await page.keyboard.press("Backspace");
    const session = await page.context().newCDPSession(page);
    for (const text of ["ni", "nihon"])
        await session.send("Input.imeSetComposition", { text, selectionStart: text.length, selectionEnd: text.length });
    await session.send("Input.insertText", { text: "日本" });
    // A missing commit can still look right until the next edit overwrites the marked range.
    await page.keyboard.type("!");
    await settle();
    assert.equal(await selected(), "Hello日本!", "IME commit");
    assert.equal(await clipboard("cut"), "Hello日本!");
    await clipboard("paste", "New message");
    assert.equal(await selected(), "New message");
    await settle();
    const top = () => page.locator("textarea").evaluate(el => el.getBoundingClientRect().top);
    const before = await top();
    await page.mouse.move(8, 155);
    await page.mouse.wheel(0, 100);
    await page.waitForFunction(y => document.querySelector("textarea").getBoundingClientRect().top < y,
        before, { timeout: 4000 });
    assert.deepEqual(errors, []);
    console.log("PASS Kit editor: typing, Backspace, composition, copy/cut/paste, wheel and caret anchor");

    await page.setViewportSize({ width: 1120, height: 820 });
    page.setDefaultTimeout(8000);
    await open();
    const control = (role, name) => page.getByRole(role, { name, exact: true });
    async function click(role, name) {
        const box = await control(role, name).boundingBox();
        assert.ok(box, name);
        await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2);
        await settle();
    }
    await click("button", "Open dialog");
    await control("button", "Save changes").waitFor();
    await page.keyboard.press("Escape");
    await control("button", "Save changes").waitFor({ state: "detached" });
    await page.waitForFunction(() => {
        const id = document.querySelector("canvas").getAttribute("aria-activedescendant");
        return document.getElementById(id)?.getAttribute("aria-label") === "Open dialog";
    });
    await page.keyboard.press("Space");
    await control("button", "Save changes").waitFor();
    await page.keyboard.press("Escape");
    await control("button", "Save changes").waitFor({ state: "detached" });

    await page.keyboard.press("Control+k");
    await page.waitForFunction(() => document.activeElement.tagName === "TEXTAREA");
    await page.keyboard.type("toast");
    await settle();
    await page.keyboard.press("Enter");
    await page.getByText("Toast from palette.", { exact: true }).waitFor();

    // The grid writes directly to the asynchronous API. Do not touch the user's clipboard.
    await page.evaluate(() => Object.defineProperty(navigator, "clipboard",
        { value: { writeText: async text => { window.gridText = text; } } }));
    await click("cell", "Ada 1");
    for (const key of ["ArrowDown", "Shift+ArrowDown", "Shift+ArrowDown", "Control+c"]) {
        await page.keyboard.press(key);
        await settle();
    }
    assert.deepEqual((await page.evaluate(() => window.gridText)).split(/\r?\n/), ["Grace 2", "Alan 3", "Edsger 4"]);
    await click("button", "Sort by score");
    await control("button", "Original order").waitFor();
    await control("grid", "People").getByRole("cell", { name: "999" }).first().waitFor();
    await click("switch", "Dark");
    assert.equal(await control("switch", "Dark").getAttribute("aria-checked"), "true");
    await page.waitForFunction(() => document.querySelector("canvas").getContext("2d").getImageData(12, 12, 1, 1).data[0] < 80);
    assert.equal(await canvas.getAttribute("data-renderer"), renderer);
    assert.deepEqual(errors, []);
    console.log("PASS KitGallery: dialog focus, palette, grid selection, copy, sorting 10,000 rows, dark theme");
}

(async () => {
    const args = gpu === "swiftshader" ? ["--enable-unsafe-webgpu", "--enable-features=Vulkan",
        "--use-vulkan=swiftshader", "--use-angle=swiftshader"] : [];
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM, args });
    try { await smoke(browser); }
    finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
