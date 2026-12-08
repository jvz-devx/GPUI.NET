#!/usr/bin/env python3
"""Expand the base and upstream scales into partial StyledExtensions declarations."""

import csv
import re
from pathlib import Path


TOOL = Path(__file__).resolve().parent
ROOT = TOOL.parents[1]


def read_table(filename):
    with (TOOL / filename).open(encoding='utf-8', newline='') as source:
        return list(csv.DictReader(source, delimiter='\t'))


def upstream_name(prefix, suffix):
    family = re.sub(r'([a-z])([A-Z])', r'\1_\2', prefix).lower()
    variant = suffix.replace('Neg', 'neg_').replace('Px1', 'px').lower()
    return family + ('_' + variant if variant else '(length)')


def setter(family, variant, parity):
    prefix, fields = family['prefix'], family['fields'].split()
    suffix, value = variant['suffix'], variant['value']
    label = 'the ' + family['label'] if parity else ', '.join(fields)
    description = variant['description']
    summary = 'Sets ' + label + (' ' + description if description else '')
    if parity:
        summary += f' (upstream `{upstream_name(prefix, suffix)}`)'
    parameter = ', Length v' if value == 'v' else ''
    assignments = ' '.join(f's.{field} = {value};' for field in fields)
    return (f'    /// <summary>{summary}.</summary>\n'
            f'    public static T {prefix}{suffix}<T>(this T e{parameter}) where T : IStyled '
            f'{{ var s = e.Style; {assignments} return e; }}')


def generate(output, families, table, parity=False):
    scales = {}
    for variant in read_table(table):
        for scale in variant['scales'].split(','):
            scales.setdefault(scale, []).append(variant)

    lines = []
    for line in (TOOL / (output.name + '.tmpl')).read_text(encoding='utf-8').splitlines():
        if line.startswith('@expand '):
            _, scale, *prefixes = line.split()
            for prefix in prefixes:
                lines.extend(setter(families[prefix], variant, parity) for variant in scales[scale])
        else:
            lines.append(line)
    output.write_bytes(('\n'.join(lines) + '\n').encode('utf-8'))


if __name__ == '__main__':
    families = {family['prefix']: family for family in read_table('families.tsv')}
    generate(ROOT / 'src/Gpx/Style/Styled.cs', families, 'base-values.tsv')
    generate(ROOT / 'src/Gpx/Styling/StyledParity.g.cs', families, 'parity-values.tsv', parity=True)
