// Model of GifDecoder.InterlacedRow (src/Gpx.Platform.Linux/Imaging/GifDecoder.cs): the image row of the n-th stored row of an
// interlaced GIF frame of height h. GIF89a stores the rows in four passes: every 8th row from 0, every 8th from 4, every 4th
// from 2, every 2nd from 1. Tied to the C# by "invariant/InterlacedRow: matches the four-pass enumeration and is a permutation"
// in tests/Gpx.Linux.Tests/InvariantProperties.cs.
//
// Implicit invariants made explicit:
//   I1 For 0 <= n < h the result is a row of the frame: 0 <= row < h (GifDecoder.Blit relies on it only through its bounds
//      check, but a wrong row there silently drops or misplaces pixels).
//   I2 Distinct stored rows go to distinct image rows (no row is written twice).
//   I3 Every image row is reached (no row is left from the previous frame): Inverse is a right inverse.
//   I4 The pass sizes p1..p4 add up to h, so the four passes consume exactly the h stored rows.
// Int bounds: GifDecoder only calls it with h <= 65535 (a 16-bit frame height), so n * 8 and h + 7 fit in an int32.

function P1(h: int): int requires h >= 0 { (h + 7) / 8 }
function P2(h: int): int requires h >= 0 { (h + 3) / 8 }
function P3(h: int): int requires h >= 0 { (h + 1) / 4 }

function Row(n: int, h: int): int
  requires 0 <= n && h >= 0
{
  if n < P1(h) then n * 8
  else if n - P1(h) < P2(h) then 4 + (n - P1(h)) * 8
  else if n - P1(h) - P2(h) < P3(h) then 2 + (n - P1(h) - P2(h)) * 4
  else 1 + (n - P1(h) - P2(h) - P3(h)) * 2
}

// I4: the four passes partition the h stored rows.
lemma PassSizes(h: int)
  requires h >= 0
  ensures P1(h) + P2(h) + P3(h) + h / 2 == h
{
}

// I1: every stored row lands inside the frame.
lemma InRange(n: int, h: int)
  requires 0 <= n < h
  ensures 0 <= Row(n, h) < h
{
  PassSizes(h);
}

// I2: injective. Rows of different passes differ mod 8 (0, 4, 2 or 6, odd); inside a pass the map is strictly increasing.
lemma Injective(a: int, b: int, h: int)
  requires 0 <= a < h && 0 <= b < h && a != b
  ensures Row(a, h) != Row(b, h)
{
  PassSizes(h);
}

function Inverse(r: int, h: int): int
  requires 0 <= r && h >= 0
{
  if r % 8 == 0 then r / 8
  else if r % 8 == 4 then P1(h) + r / 8
  else if r % 4 == 2 then P1(h) + P2(h) + r / 4
  else P1(h) + P2(h) + P3(h) + r / 2
}

// I3: every row of the frame is the image of a stored row.
lemma Surjective(r: int, h: int)
  requires 0 <= r < h
  ensures 0 <= Inverse(r, h) < h && Row(Inverse(r, h), h) == r
{
  PassSizes(h);
}

// The int32 bound: with h <= 65535, n < h, every intermediate (n * 8, h + 7) is far below int.MaxValue.
lemma NoOverflow(n: int, h: int)
  requires 0 <= n < h <= 65535
  ensures n * 8 <= 0x7FFF_FFFF && h + 7 <= 0x7FFF_FFFF
{
}
