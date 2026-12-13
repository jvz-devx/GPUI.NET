// Offline test of the actual static output. Playwright fulfills every request from disk.
const { chromium } = require("playwright");
const assert = require("node:assert/strict");
const path = require("node:path");

async function smoke(browser) {
    const site = path.resolve(process.argv[2]);
    const page = await browser.newPage({ viewport: { width: 400, height: 300 }, deviceScaleFactor: 1.5 });
    const errors = [];
    page.on("pageerror", e => { console.error(e); errors.push(e); });
    page.on("console", msg => { if (msg.type() === "error") console.error(msg.text()); });
    await page.route("**/*", route => {
        const url = new URL(route.request().url());
        const file = path.resolve(site, "." + url.pathname);
        if (url.origin !== "http://localhost" || !file.startsWith(site + path.sep)) return route.abort();
        return route.fulfill({ path: file });
    });
    await page.goto("http://localhost/index.html");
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
    assert.deepEqual(errors, []);
    console.log("PASS Counter: glyphs, pointer, arrows, 1.5x DPR and resize");
}

(async () => {
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM });
    try { await smoke(browser); }
    finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
