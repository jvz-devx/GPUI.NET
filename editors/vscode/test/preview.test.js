const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const { codeLenses, launch } = require('../preview');

function document(source) {
    return {
        uri: { fsPath: '/work/Views/My sample.cs' },
        getText: () => source,
        positionAt: offset => ({ line: source.slice(0, offset).split('\n').length - 1 })
    };
}

test('one Preview lens for each sample in KitGallery, in source order', () => {
    const file = path.resolve(__dirname, '../../../examples/KitGallery/GalleryView.cs');
    const doc = document(fs.readFileSync(file, 'utf8'));
    const lines = doc.getText().split('\n');
    const lenses = codeLenses(doc);
    assert.deepEqual(lenses.map(l => lines[l.line].trim().split('"')[1]), ['Buttons', 'Busy']);
    assert.deepEqual(lenses[1].command, {
        title: 'Preview', command: 'gpx.preview', arguments: [doc.uri, 1]
    });
});

test('qualified, multiline and suffix forms, without comments or string contents', () => {
    const doc = document([
        '// [Preview]', '/*', '[Preview]', '*/', 'var doc = """', '[Preview]', '""";',
        'var text = @"', '[Preview]', '";', 'var x = "[Preview]";',
        '[NotPreview]', '[Previewable]', '[Gpx.PreviewAttribute("Card")]',
        'static Div A() => Ui.Div();', '  [global::Gpx.Preview(', '     "Busy")]', 'static Div B() => Ui.Div();',
        '[Preview] static Div C() => Ui.Div();'
    ].join('\r\n'));
    assert.deepEqual(codeLenses(doc).map(l => l.line), [13, 15, 18]);
});

test('launch uses one-based source line and literal arguments on Unix and Windows', () => {
    const source = '/work/A & B/Foo $(test).cs';
    assert.deepEqual(launch('linux', '/repo', source, 12, '/work/A & B/App.csproj'), {
        program: '/repo/gx', args: ['preview', source, '--line', '13', '--project', '/work/A & B/App.csproj']
    });
    const win = launch('win32', 'C:\\repo', 'C:\\A & B\\Foo.cs', 0);
    assert.equal(win.program, 'powershell.exe');
    assert.deepEqual(win.args.slice(-6), ['-File', 'C:\\repo\\gx.ps1', 'preview', 'C:\\A & B\\Foo.cs', '--line', '1']);
});
