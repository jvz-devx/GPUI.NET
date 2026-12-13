const fs = require('node:fs');
const path = require('node:path');
const { codeLenses, launch } = require('./preview');

// Declared under contributes.taskDefinitions in package.json; VS Code logs an error for undeclared task types.
const TaskType = 'gpx-preview';

function checkout(source, configured) {
    let dir = configured || path.dirname(source);
    while (path.isAbsolute(dir)) {
        if (fs.existsSync(path.join(dir, 'Gpx.slnx')) && fs.existsSync(path.join(dir, 'scripts', 'gx.cs'))) return dir;
        if (configured || dir === path.dirname(dir)) break;
        dir = path.dirname(dir);
    }
    throw new Error('Open a GPUI.NET checkout or set gpxPreview.checkout to its absolute path.');
}

async function preview(vscode, uri, index) {
    const { workspace, window, tasks } = vscode;
    if (!workspace.isTrusted) throw new Error('Gpx previews run project code. Trust this workspace first.');
    const editor = window.activeTextEditor;
    const doc = uri ? await workspace.openTextDocument(uri) : editor?.document;
    const folder = doc && workspace.getWorkspaceFolder(doc.uri);
    if (!folder || doc.uri.scheme !== 'file' || doc.languageId !== 'csharp')
        throw new Error('Open a C# file in a local workspace folder.');
    if (index === undefined) {
        const line = editor.selection.active.line;
        index = codeLenses(doc).findLastIndex(lens => lens.line <= line);
    }
    if (doc.isDirty && !await doc.save()) throw new Error('Save the file before previewing it.');
    // Formatting on save can move the attribute.
    const lens = codeLenses(doc)[index];
    if (!lens) throw new Error('Place the cursor on or below a [Preview] attribute.');
    const config = workspace.getConfiguration('gpxPreview', doc.uri);
    const root = checkout(doc.uri.fsPath, config.get('checkout'));
    const project = config.get('project');
    const { program, args } = launch(process.platform, root, doc.uri.fsPath, lens.line,
        project && path.resolve(folder.uri.fsPath, project));

    // Each running preview gets the next slot, so its window opens offset from the others.
    const slot = (tasks.taskExecutions ?? []).filter(e => e.task.definition?.type === TaskType).length;
    const env = { GPX_PREVIEW_SLOT: String(slot) }; // VS Code merges this into the parent environment.
    const task = new vscode.Task({ type: TaskType, file: doc.uri.fsPath, line: lens.line },
        folder, 'Preview ' + path.basename(doc.uri.fsPath) + ':' + (lens.line + 1), 'Gpx',
        new vscode.ProcessExecution(program, args, { cwd: root, env }), []);
    task.presentationOptions = { reveal: vscode.TaskRevealKind.Always, focus: false, panel: vscode.TaskPanelKind.Dedicated };
    await tasks.executeTask(task);
}

function register(context, vscode) {
    context.subscriptions.push(
        vscode.languages.registerCodeLensProvider({ scheme: 'file', language: 'csharp' }, {
            provideCodeLenses(document) {
                return codeLenses(document).map(({ line, command }) =>
                    new vscode.CodeLens(new vscode.Range(line, 0, line, 0), command));
            }
        }),
        vscode.commands.registerCommand('gpx.preview', (...args) =>
            preview(vscode, ...args).catch(error => vscode.window.showErrorMessage(error.message)))
    );
}

module.exports = { activate: context => register(context, require('vscode')), register };
