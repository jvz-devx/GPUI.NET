// Rejected: the only attribute silently skips every other member, so Bad is never checked.
lemma {:only} Trivial()
  ensures 1 == 1
{
}

lemma Bad()
  ensures 1 == 2
{
}
