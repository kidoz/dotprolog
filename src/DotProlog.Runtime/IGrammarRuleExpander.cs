namespace DotProlog.Runtime;

// Expand before resolving the target so assertion, indexing and inspection
// all use the same Head :- Body term, including its shared variables.
internal interface IGrammarRuleExpander
{
    Cell ExpandGrammarRule(Machine machine, Cell rule);
}
