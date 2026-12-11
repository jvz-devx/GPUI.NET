// Control: a real proof. proofs/selftest.sh requires check.sh to pass it, so the rejections next to it are not a broken setup.
lemma Good(x: int)
  requires x > 0
  ensures x + 1 > 1
{
}
