const path = require('node:path');

// Keep offsets intact, including CRLF. The host resolves the method from the
// compiler's file/line metadata, so the lens needn't parse C# signatures.
function codeLenses(document) {
    const source = document.getText();
    if (!source.includes('Preview')) return [];
    const trivia = /\/\/[^\r\n]*|\/\*[\s\S]*?(?:\*\/|$)|("{3,})[\s\S]*?(?:\1|$)|@\$?"(?:[^"]|"")*"|"(?:\\.|[^"\\\r\n])*"|'(?:\\.|[^'\\\r\n])+'/g;
    const code = source.replace(trivia, text => ' '.repeat(text.length));
    const attribute = /\[\s*(?:global::)?(?:Gpx\.)?Preview(?:Attribute)?(?=\s*[(\]])/g;
    return Array.from(code.matchAll(attribute), (match, index) => ({
        line: document.positionAt(match.index + match[0].indexOf('Preview')).line,
        command: { title: 'Preview', command: 'gpx.preview', arguments: [document.uri, index] }
    }));
}

function launch(platform, root, source, line, project) {
    const args = ['preview', source, '--line', String(line + 1)];
    if (project) args.push('--project', project);
    if (platform === 'win32') {
        return {
            program: 'powershell.exe',
            args: ['-NoLogo', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', path.win32.join(root, 'gx.ps1'), ...args]
        };
    }
    return { program: path.posix.join(root, 'gx'), args };
}

module.exports = { codeLenses, launch };
