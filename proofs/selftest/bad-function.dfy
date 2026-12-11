// Rejected: a function without a body has an unproved postcondition.
function F(): int
  ensures false

lemma Bad()
  ensures 1 == 2
{
  var _ := F();
}
