#!/usr/bin/perl
# Prints the SHA-256 of a thin 64-bit Mach-O with LC_UUID zeroed and the LC_CODE_SIGNATURE blob cut off (agent E).
# ld64 gives every Native AOT link a fresh LC_UUID and the linker's ad-hoc signature hashes it, so two builds of identical code
# differ only there; this hash is equal when everything else is byte-identical. Usage: macho-norm-hash.pl <file>
use strict; use warnings; use Digest::SHA qw(sha256_hex);
my $f = shift or die "usage: $0 <file>\n";
open(my $fh, '<:raw', $f) or die "$f: $!\n"; local $/; my $b = <$fh>; close $fh;
my ($magic, $ncmds) = unpack('V x12 V', $b);
die "$f: not a 64-bit little-endian Mach-O\n" unless $magic == 0xfeedfacf;
my ($off, $end) = (32, length $b);
for (1 .. $ncmds) {
  my ($cmd, $size) = unpack("x$off V V", $b);
  if ($cmd == 0x1b) { substr($b, $off + 8, 16) = "\0" x 16; }
  elsif ($cmd == 0x1d) { my ($dataoff) = unpack('x' . ($off + 8) . ' V', $b); $end = $dataoff; }
  $off += $size;
}
print sha256_hex(substr($b, 0, $end)), "\n";
