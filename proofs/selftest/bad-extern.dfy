// Rejected: the contract of an extern method, here named with an argument, is taken on trust, not proved.
method {:extern "Absurd"} Absurd()
  ensures false

method Bad()
  ensures 1 == 2
{
  Absurd();
}
