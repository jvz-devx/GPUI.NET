// Rejected: a method allowed not to terminate proves any postcondition by calling itself.
method Bad()
  ensures 1 == 2
  decreases *
{
  Bad();
}
