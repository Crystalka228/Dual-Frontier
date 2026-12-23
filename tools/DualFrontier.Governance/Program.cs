using DualFrontier.Governance;

// The default for each regular expression of the process. A pattern that a document drives into endless
// backtracking then ends the run with an error, where it would hang the run and the hosted check.
AppDomain.CurrentDomain.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", TimeSpan.FromSeconds(10));

return GovernanceCli.Run(args);
