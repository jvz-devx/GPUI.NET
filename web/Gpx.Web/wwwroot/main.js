import { start } from "./browser.js";

try {
    const { dotnet } = await import("./_framework/dotnet.js");
    const example = new URLSearchParams(location.search).get("example") ?? "KitGallery";
    await start(await dotnet.withApplicationArguments(example).create(), document.querySelector("canvas"));
    document.getElementById("status").remove();
} catch (error) {
    document.getElementById("status").textContent = "Gpx could not start: " + error;
    throw error;
}
