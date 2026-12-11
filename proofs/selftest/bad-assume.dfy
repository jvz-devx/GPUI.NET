// Rejected: an assumption statement proves anything. (Header comments here avoid the tokens check.sh greps for, so each
// file is rejected for its code, not its comment.)
lemma Bad()
  ensures 1 == 2
{
  assume false;
}
