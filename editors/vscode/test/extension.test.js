const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { register } = require('../extension');

// Exercise the registered provider and command together, without an installed VS Code.
function editor() {
    const root = path.resolve(__dirname, '../../..');
    const doc = {
        languageId: 'csharp',
        uri: { scheme: 'file', fsPath: path.join(root, 'examples', 'KitGallery', 'GalleryView.cs') },
        isDirty: true,
        getText: () => (doc.isDirty ? '' : '\n') + '[Preview]\nstatic Div A() => Ui.Div();\n[Preview]\nstatic Div B() => Ui.Div();',
        positionAt: offset => ({ line: doc.getText().slice(0, offset).split('\n').length - 1 }),
        save: async () => { doc.isDirty = false; return true; }
    };
    const state = { root, doc, tasks: [], errors: [] };
    const api = {
        commands: { registerCommand(name, command) { state.name = name; state.command = command; } },
        languages: { registerCodeLensProvider(filter, provider) { state.provider = provider; } },
        workspace: {
            isTrusted: true, openTextDocument: async () => doc, getWorkspaceFolder: () => ({ uri: { fsPath: root } }),
            getConfiguration: () => ({ get: () => '' })
        },
        window: {
            activeTextEditor: { document: doc, selection: { active: { line: 3 } } },
            showErrorMessage: message => state.errors.push(message)
        },
        tasks: { executeTask: task => state.tasks.push(task) },
        Range: class { constructor(line) { this.line = line; } },
        CodeLens: class { constructor(range, command) { Object.assign(this, { range, command }); } },
        Task: class { constructor(definition, scope, name, source, execution) { Object.assign(this, { definition, execution }); } },
        TaskPanelKind: {}, TaskRevealKind: {},
        ProcessExecution: class { constructor(program, args, options) { Object.assign(this, { program, args, options }); } }
    };
    register({ subscriptions: [] }, api);
    return { ...state, api };
}

test('clicking the second lens saves, accounts for formatting and runs the matching file', async () => {
    const e = editor();
    const lens = e.provider.provideCodeLenses(e.doc)[1];
    assert.equal(lens.command.command, e.name);
    await e.command(...lens.command.arguments);
    assert.deepEqual(e.errors, []);
    assert.equal(e.doc.isDirty, false);
    assert.deepEqual(e.tasks[0].execution.args.slice(-4), ['preview', e.doc.uri.fsPath, '--line', '4']);
    assert.equal(e.tasks[0].execution.options.cwd, e.root);
});

test('the palette command refuses untrusted workspaces and cancelled saves', async () => {
    const e = editor();
    e.api.workspace.isTrusted = false;
    await e.command();
    assert.match(e.errors[0], /trust/i);
    assert.equal(e.doc.isDirty, true);
    e.api.workspace.isTrusted = true;
    e.doc.save = async () => false;
    await e.command();
    assert.match(e.errors[1], /save/i);
    assert.deepEqual(e.tasks, []);
});

test('the task type is declared, so VS Code runs it without logging an error', () => {
    const manifest = require('../package.json');
    const declared = (manifest.contributes.taskDefinitions ?? []).map(d => d.type);
    const e = editor();
    return e.command(...e.provider.provideCodeLenses(e.doc)[0].command.arguments).then(() => {
        assert.deepEqual(e.errors, []);
        assert.ok(declared.includes(e.tasks[0].definition.type), `task type ${e.tasks[0].definition.type} not in ${declared}`);
        for (const key of Object.keys(e.tasks[0].definition).filter(k => k !== 'type'))
            assert.ok(manifest.contributes.taskDefinitions[0].properties[key], `property ${key} not declared`);
    });
});

test('a second preview gets the next window slot', async () => {
    const e = editor();
    const lenses = () => e.provider.provideCodeLenses(e.doc);
    await e.command(...lenses()[0].command.arguments);
    assert.equal(e.tasks[0].execution.options.env.GPX_PREVIEW_SLOT, '0');
    e.api.tasks.taskExecutions = [{ task: e.tasks[0] }];
    await e.command(...lenses()[1].command.arguments);
    assert.equal(e.tasks[1].execution.options.env.GPX_PREVIEW_SLOT, '1');
});
