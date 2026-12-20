"""Independent models for ordering, logical updates, module lookup and grammar rules."""

from dataclasses import dataclass
from itertools import product

from iso_property_model import FactProgram, ground_order_key, list_term, term_text


def shuffled(items, next_int):
    values = list(items)
    for i in range(len(values) - 1, 0, -1):
        j = next_int(i + 1)
        values[i], values[j] = values[j], values[i]
    return tuple(values)


def order_key(term):
    # Part 1 puts all floats before integers, even numerically smaller integers.
    return (-1, term) if isinstance(term, float) else ground_order_key(term)


def ordered_text(term):
    return f"float:{term:g}" if isinstance(term, float) else term_text(term)


@dataclass(frozen=True)
class Ordering(FactProgram):
    facts: tuple[tuple, ...]
    rule = "ordering"

    def arguments(self, fact):
        terms = [term_text(t) for t in fact]
        # Descending positions expose a keysort that breaks ties by comparing the value.
        pairs = [f"({term})-{len(terms) - i}" for i, term in enumerate(terms)]
        return f"[{','.join(terms)}], [{','.join(pairs)}]"

    def body(self, predicate):
        return f"""{predicate}(Terms, Pairs), Terms = [A,B|_],
    ( sort(Terms, Unique), sort(Unique, Unique), X = unique, Y = Unique
    ; keysort(Pairs, Stable), X = stable, Y = Stable
    ; compare(C, A, B),
      ( C == (<) -> A @< B, Y = less
      ; C == (=) -> A == B, Y = equal
      ; C == (>), A @> B, Y = greater ),
      X = compare(A, B)
    )"""

    def events(self):
        for terms in self.facts:
            if len(terms) < 2:
                continue
            keys = list(map(order_key, terms))
            unique = dict(zip(keys, map(ordered_text, terms)))
            yield f"X=unique Y={list_term(unique[key] for key in sorted(unique))}"
            pairs = (f'"-"({ordered_text(terms[i])},{len(terms) - i})'
                     for i in sorted(range(len(terms)), key=keys.__getitem__))
            yield f"X=stable Y={list_term(pairs)}"
            a, b = keys[:2]
            relation = "less" if a < b else "greater" if a > b else "equal"
            yield f"X=compare({ordered_text(terms[0])},{ordered_text(terms[1])}) Y={relation}"
        yield "end"


def ordering(next_int):
    n = 1 + next_int(9999)
    atom = "abc"[next_int(3)]
    pair = ("pair", atom, n)
    box = ("box", n)
    return Ordering(((float(n), -n, n, float(n), -n), (atom, atom, "z", n, atom),
                     (), (pair, box, ("a", n, atom), pair, ("box", -n)),
                     shuffled((("box", pair), ("box", box), n, atom, ("box", pair)), next_int)))


@dataclass(frozen=True)
class Updates(FactProgram):
    facts: tuple[tuple[str, int], ...]
    rule = "updates"

    def arguments(self, fact):
        tag, value = fact
        return f"{tag}({value})"

    def body(self, predicate):
        return f"""assertz(journal(anchor)),
    ( {predicate}(Item), assertz(journal(Item)), fail
    ; retractall(journal(expired(_))),
      ( clause(journal(Y), true),
        ( Y == anchor ->
            retractall(journal(drop(_))), asserta(journal(front)), assertz(journal(last))
        ; true ), X = snapshot
      ; journal(Y), X = fresh
      ; retract(journal(keep(V))), assertz(journal(keep(V))), X = moved, Y = V
      ; journal(Y), X = final
      )
    )"""

    def events(self):
        live = [f"{tag}({n})" for tag, n in self.facts if tag != "expired"]
        for value in ["anchor", *live]:
            yield f"X=snapshot Y={value}"
        kept = [n for tag, n in self.facts if tag == "keep"]
        for value in ["front", "anchor", *(f"keep({n})" for n in kept), "last"]:
            yield f"X=fresh Y={value}"
        # Retract sees only the original occurrences, even when each one is reasserted.
        for n in kept:
            yield f"X=moved Y={n}"
        final = ["front", "anchor", "last", *(f"keep({n})" for n in kept)]
        for value in final:
            yield f"X=final Y={value}"
        yield "end"
        for value in final:
            yield "db " + value


def updates(next_int):
    a = 1 + next_int(9999)
    b = a + 1 + next_int(100)
    facts = [("keep", a), ("drop", a), ("keep", b), ("drop", b), ("keep", a)]
    return Updates(shuffled([*facts, ("expired", b)], next_int))


@dataclass(frozen=True)
class Modules:
    facts: tuple[tuple[str, int], ...]
    rule = "modules"

    def source(self, name):
        # The harness invokes the user predicate. Lookup within the client uses ISO modules.
        store, bridge, client = (f"{part}_{name}" for part in ("store", "bridge", "client"))
        rows = "\n".join(f"row({tag}, {n})." for tag, n in self.facts)
        return rf""":- module({store}).
:- export([item/1, other/1]).
:- end_module({store}).
:- module({bridge}).
:- reexport({store}, [item/1]).
:- end_module({bridge}).
:- module({client}).
:- export(check/2).
:- end_module({client}).

:- body({store}).
{rows}
item(V) :- row(public, V).
other(V) :- row(remote, V).
:- end_body({store}).

:- body({client}).
:- import({bridge}, [item/1]).
other(local).
check(X, Y) :-
    ( item(Y), X = imported
    ; call(other(Y)), X = local
    ; {store}:other(Y), X = qualified
    ; {bridge}:call(item(Y)), X = reexported
    ; predicate_property(item(_), imported_from({bridge})),
      predicate_property(item(_), defined_in({store})),
      predicate_property(other(_), defined_in({client})),
      \+ predicate_property({bridge}:other(_), exported),
      \+ current_predicate(row/2), X = visibility, Y = private
    ).
:- end_body({client}).

:- body(user).
:- dynamic(journal/1).
{name}(X, Y) :- {client}:check(X, Y).
:- end_body(user).
"""

    def events(self):
        public = [n for tag, n in self.facts if tag == "public"]
        for n in public:
            yield f"X=imported Y={n}"
        yield "X=local Y=local"
        for tag, n in self.facts:
            if tag == "remote":
                yield f"X=qualified Y={n}"
        for n in public:
            yield f"X=reexported Y={n}"
        yield "X=visibility Y=private"
        yield "end"


def modules(next_int):
    a = 1 + next_int(9999)
    b = a + 1 + next_int(100)
    facts = (("public", a), ("remote", -a), ("hidden", b), ("public", b), ("public", a), ("remote", -b))
    return Modules(shuffled(facts, next_int))


def prefixes(tokens):
    """Enumerate segmentations with one token first, then equal pairs, then the empty prefix."""
    for size in (1, 2):
        if len(tokens) >= size and tokens[0] > 0 and tokens[0] == tokens[size - 1]:
            for parsed, rest in prefixes(tokens[size:]):
                yield (tokens[0], *parsed), rest
    yield (), tokens


@dataclass(frozen=True)
class Grammar(FactProgram):
    facts: tuple[tuple[int, ...], ...]
    rule = "dcg"

    def arguments(self, fact):
        return str(list(fact))

    def source(self, name):
        p = "sample_" + name
        return super().source(name) + f"""
peek_{p}(A), [A] --> [A].
unit_{p}(A) --> [A], {{A > 0}}.
unit_{p}(A) --> [A,A], {{A > 0}}.
seq_{p}([A|As]) --> unit_{p}(A), seq_{p}(As).
seq_{p}([]) --> [].
"""

    def body(self, predicate):
        return f"""{predicate}(Input), phrase(peek_{predicate}(First), Input, Input),
    ( phrase(seq_{predicate}(Tree), Input, Rest), X = prefix(Tree), Y = Rest
    ; phrase(seq_{predicate}(Tree), Input), X = full, Y = Tree
    ; First > 0, phrase(seq_{predicate}([First, First]), Tokens), X = generated, Y = Tokens
    )"""

    def events(self):
        for tokens in self.facts:
            if not tokens:
                continue
            parses = list(prefixes(tokens))
            for tree, rest in parses:
                yield f"X=prefix({list_term(tree)}) Y={list_term(rest)}"
            for tree, rest in parses:
                if not rest:
                    yield f"X=full Y={list_term(tree)}"
            if tokens[0] > 0:
                for a, b in product((1, 2), repeat=2):
                    yield f"X=generated Y={list_term(tokens[:1] * (a + b))}"
        yield "end"


def dcg(next_int):
    a = 1 + next_int(999)
    b = a + 1 + next_int(99)
    mixed = tuple((a, b)[next_int(2)] for _ in range(3 + next_int(3)))
    return Grammar(((a, a, b), (), (b, b, b), (a, 0, b), (0,), mixed))
