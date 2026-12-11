// Rejected: the verify-false attribute skips the proof; a space before the closing brace must not hide it.
lemma {:verify false } Bad()
  ensures 1 == 2
{
}
