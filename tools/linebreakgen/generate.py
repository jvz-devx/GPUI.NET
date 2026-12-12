#!/usr/bin/env python3
"""Generate the UAX #14 line break table (src/Gpx/Text/LineBreakData.g.cs) and the conformance test data
(tests/Gpx.Core.Tests/Unicode/LineBreakTest.txt) from the Unicode Character Database.

Usage: generate.py <ucd-dir>, where <ucd-dir> holds these Unicode 17.0.0 files (https://www.unicode.org/Public/17.0.0/ucd/):
LineBreak.txt, EastAsianWidth.txt, extracted/DerivedGeneralCategory.txt, emoji/emoji-data.txt and
auxiliary/LineBreakTest.txt, all flat in the one directory. The data is under the Unicode licence
(https://www.unicode.org/license.txt), which allows redistribution with the copyright notice kept.

The table resolves what UAX #14 rule LB1 and the rules' extra properties need, so the runtime does one lookup per code point:
AI, SG and XX become AL; SA becomes CM for general categories Mn and Mc and AL otherwise; CJ becomes NS; QU is split by
general category Pi and Pf (LB15a, LB15b, LB19); bit 6 marks East_Asian_Width F, W and H (LB19a, LB30); bit 7 marks
unassigned Extended_Pictographic code points (LB30b). Unlisted code points take the files' @missing values (as the Unicode
test data does), not the wider defaults the LineBreak.txt header describes in prose.
"""

from itertools import groupby
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
VERSION = '17.0.0'

# Runtime classes, in the order of Gpx.LineBreakClass. QU_Pi and QU_Pf exist only in the table.
CLASSES = ['BK', 'CR', 'LF', 'NL', 'SP', 'ZW', 'ZWJ', 'CM', 'WJ', 'GL', 'BA', 'HY', 'HH', 'BB', 'B2', 'CB', 'OP', 'CL', 'CP',
           'EX', 'IS', 'SY', 'NS', 'QU', 'IN', 'NU', 'PR', 'PO', 'AL', 'HL', 'ID', 'EB', 'EM', 'JL', 'JV', 'JT', 'H2', 'H3', 'RI',
           'AK', 'AP', 'AS', 'VF', 'VI', 'QU_Pi', 'QU_Pf']
EAST_ASIAN, PICTOGRAPHIC = 0x40, 0x80
MAX = 0x110000
DENSE_END = 0x20000  # Only a handful of non-default ranges above the first two planes.
SHIFT = 5
BLOCK = 1 << SHIFT


def ranges(path, missing=False):
    """(first, last, value) for every data line of a UCD file, or for its @missing lines."""
    for line in Path(path).read_text(encoding='utf-8').splitlines():
        if missing:
            if not line.startswith('# @missing:'):
                continue
            line = line[len('# @missing:'):]
        line = line.split('#', 1)[0].strip()
        if not line:
            continue
        cps, value = [f.strip() for f in line.split(';')[:2]]
        first, _, last = cps.partition('..')
        yield int(first, 16), int(last or first, 16), value


def fill(table, first, last, value):
    table[first:last + 1] = [value] * (last + 1 - first)


def load(ucd):
    def prop(name, default):
        table = [default] * MAX
        for missing in (True, False):
            for first, last, value in ranges(ucd / name, missing):
                fill(table, first, last, value)
        return table
    lb = prop('LineBreak.txt', 'XX')
    ea = prop('EastAsianWidth.txt', 'N')
    gc = prop('DerivedGeneralCategory.txt', 'Cn')
    xp = [False] * MAX
    for first, last, value in ranges(ucd / 'emoji-data.txt'):
        if value == 'Extended_Pictographic':
            fill(xp, first, last, True)

    values = bytearray(MAX)
    for cp in range(MAX):
        c = lb[cp]
        if c in ('AI', 'SG', 'XX'):
            c = 'AL'
        elif c == 'SA':
            c = 'CM' if gc[cp] in ('Mn', 'Mc') else 'AL'
        elif c == 'CJ':
            c = 'NS'
        elif c == 'QU' and gc[cp] in ('Pi', 'Pf'):
            c = 'QU_' + gc[cp]
        values[cp] = (CLASSES.index(c) | (EAST_ASIAN if ea[cp] in ('F', 'W', 'H') else 0)
                      | (PICTOGRAPHIC if xp[cp] and gc[cp] == 'Cn' else 0))
    return values


def table(values):
    """Store offsets instead of block numbers so adjacent blocks can share a suffix/prefix."""
    # Keep Latin-1 contiguous for the single-load fast path.
    blocks, index = bytearray(values[:256]), list(range(0, 256, BLOCK))
    for start in range(256, DENSE_END, BLOCK):
        block = values[start:start + BLOCK]
        offset = blocks.find(block)
        if offset < 0:
            overlap = BLOCK - 1
            while overlap and not blocks.endswith(block[:overlap]):
                overlap -= 1
            offset = len(blocks) - overlap
            blocks.extend(block[overlap:])
        index.append(offset)
    assert max(index) < 65536
    return index, blocks


def sparse_cases(values):
    start = DENSE_END
    for value, group in groupby(values[DENSE_END:]):
        end = start + sum(1 for _ in group)
        if value != CLASSES.index('AL'):
            yield f'        >= 0x{start:X} and < 0x{end:X} => {value},'
        start = end


def rows(numbers, per_line, width):
    out = []
    for i in range(0, len(numbers), per_line):
        out.append('        ' + ', '.join(f'{n:{width}}' for n in numbers[i:i + per_line]) + ',')
    return '\n'.join(out)


def csharp(values, index, blocks):
    cases = '\n'.join(sparse_cases(values))
    names = '\n'.join(f'    {name},' for name in CLASSES[:-2])
    return f'''// Generated by tools/linebreakgen/generate.py from the Unicode Character Database {VERSION}
// (LineBreak.txt, EastAsianWidth.txt, DerivedGeneralCategory.txt, emoji-data.txt). Do not edit; regenerate.
// Unicode data: Copyright (c) 1991-2025 Unicode, Inc. Distributed under the Unicode licence,
// https://www.unicode.org/license.txt.
namespace Gpx;

/// <summary>Line_Break classes after UAX #14 rule LB1 (AI, SG, XX and unmarked SA are AL; SA marks are CM; CJ is NS).</summary>
internal enum LineBreakClass : byte
{{
{names}
}}

internal static partial class LineBreaker
{{
    /// <summary>Unicode version of the line break data.</summary>
    public const string UnicodeVersion = "{VERSION}";

    // Values: the class in bits 0-5 (LineBreakClass, then {len(CLASSES) - 2} = QU with gc=Pi, {len(CLASSES) - 1} = QU with gc=Pf), bit 6
    // set for East_Asian_Width F, W and H, bit 7 for unassigned (gc=Cn) Extended_Pictographic code points.
    const int QuPi = {len(CLASSES) - 2}, QuPf = {len(CLASSES) - 1}, EastAsianBit = 0x{EAST_ASIAN:02X}, PictographicBit = 0x{PICTOGRAPHIC:02X};

    const int DenseEnd = 0x{DENSE_END:X}, BlockShift = {SHIFT}, BlockMask = {BLOCK - 1};

    static byte SparseValue(int cp) => cp switch
    {{
{cases}
        _ => (byte)LineBreakClass.AL,
    }};

    static ReadOnlySpan<ushort> Index =>
    [
{rows(index, 20, 5)}
    ];

    static ReadOnlySpan<byte> Blocks =>
    [
{rows(list(blocks), 32, 3)}
    ];
}}
'''


def test_data(ucd):
    lines = (ucd / 'LineBreakTest.txt').read_text(encoding='utf-8').splitlines()
    header = []
    for line in lines:
        if not line.startswith('#'):
            break
        header.append(line)
    cases = [re.sub(r'\s*#.*$', '', line) for line in lines if line and not line.startswith('#')]
    note = [f'# The test lines of LineBreakTest-{VERSION}.txt without their comments (tools/linebreakgen/generate.py).']
    return '\n'.join(header[:5] + note + cases) + '\n'


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    ucd = Path(sys.argv[1])
    values = load(ucd)
    index, blocks = table(values)
    (ROOT / 'src/Gpx/Text/LineBreakData.g.cs').write_text(csharp(values, index, blocks), encoding='utf-8', newline='\n')
    out = ROOT / 'tests/Gpx.Core.Tests/Unicode/LineBreakTest.txt'
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(test_data(ucd), encoding='utf-8', newline='\n')
    print(f'{len(index)} offsets, {2 * len(index) + len(blocks)} bytes')


if __name__ == '__main__':
    main()
