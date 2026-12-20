"""Shared Prolog source rendering and independent term models for generated tests."""


class FactProgram:
    """Each fact supplies one possible input to the generated predicate."""

    def source(self, name):
        predicate = "sample_" + name
        lines = [":- dynamic(journal/1)."]
        lines.extend(f"{predicate}({self.arguments(fact)})." for fact in self.facts)
        lines.append(f"{name}(X, Y) :-\n    " + self.body(predicate) + ".")
        return "\n".join(lines) + "\n"


def list_term(items):
    """Use the differential host's canonical term notation for [] and ./2."""
    tail = '"[]"'
    for item in reversed(list(items)):
        tail = f'"."({item},{tail})'
    return tail


def term_text(term, labels=None):
    """Render a finite term as Prolog source or number variables in first-occurrence order."""
    if isinstance(term, tuple):
        name, *args = term
        return name + "(" + ",".join(term_text(arg, labels) for arg in args) + ")"
    if labels is not None and isinstance(term, str) and term[0].isupper():
        return labels.setdefault(term, "$" + str(len(labels)))
    return str(term)


def ground_order_key(term):
    # Compounds compare by arity, then functor name, then their arguments recursively.
    if isinstance(term, int):
        return (0, term)
    if isinstance(term, str):
        return (1, term)
    return (2, len(term) - 1, term[0], tuple(ground_order_key(arg) for arg in term[1:]))
