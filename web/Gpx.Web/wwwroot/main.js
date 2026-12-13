import { start } from "./browser.js";

try {
    const { dotnet } = await import("./_framework/dotnet.js");
    await start(await dotnet.create(), document.querySelector("canvas"));
    document.getElementById("status").remove();
} catch (error) {
    document.getElementById("status").textContent = "Gpx could not start: " + error;
    throw error;
}
