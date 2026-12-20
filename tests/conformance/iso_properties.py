"""Finite Prolog programs with independent answer models. Keep v1 IDs tied to the same program and oracle across replays."""

import re
from dataclasses import dataclass
from itertools import product

MAX_SEED = 2**32 - 1
MAX_COUNT = 32
FAMILIES = ("walk", "unification", "sharing", "backtracking", "arithmetic", "database", "control", "collection",
            "terms", "roundtrip", "syntax", "exceptions", "streams", "positions", "redirection", "fileterms",
            "operators", "readerflags", "atoms")
CASE = re.compile(r"property#(" + "|".join(FAMILIES) + r")_v1_(0|[1-9][0-9]{0,9})")


def valid(case):
    match = CASE.fullmatch(case)
    return match is not None and int(match[2]) <= MAX_SEED


def identity(case):
    match = CASE.fullmatch(case)
    if not match or int(match[2]) > MAX_SEED:
        raise ValueError(f"Unknown property case {case!r}")
    return match[1], int(match[2])


def selection(seed, count, family="walk"):
    if count is None:
        count = 16 if seed is None else 1
    if seed is None:
        seed = 0
    if not 1 <= count <= MAX_COUNT or not 0 <= seed <= MAX_SEED - count + 1:
        raise ValueError(f"Select 1–{MAX_COUNT} consecutive seeds within 0–{MAX_SEED}")
    families = FAMILIES if family == "all" else (family,)
    return [f"property#{kind}_v1_{n}" for kind in families for n in range(seed, seed + count)]


@dataclass(frozen=True)
class Walk:
    start: str
    steps: int
    facts: tuple[tuple[str, str, int], ...]
    rule: str

    @property
    def edges(self):
        return self.facts

    def source(self, name):
        edge = "edge_" + name
        lines = [":- dynamic(journal/1)."]
        lines.extend(f"{edge}({a}, {b}, {w})." for a, b, w in self.edges)
        nodes = [self.start] + [f"N{i}" for i in range(1, self.steps + 1)]
        weights = [f"W{i}" for i in range(1, self.steps + 1)]
        goals = [f"{edge}({nodes[i]}, {nodes[i+1]}, {w})" for i, w in enumerate(weights)]
        if self.rule == "first":
            goals.insert(1, "!")
        elif self.rule == "cycle":
            goals.append(f"{nodes[-1]} = {self.start}")
        elif self.rule == "no_return":
            goals.append(f"\\+ {edge}({nodes[-1]}, {self.start}, _)")
        goals.extend([f"X = path({', '.join(nodes)})", "Y is " + " + ".join(weights)])
        lines.append(f"{name}(X, Y) :-\n    " + ",\n    ".join(goals) + ".")
        return "\n".join(lines) + "\n"

    def events(self):
        # A Cartesian product of ordered edge occurrences preserves parallel and duplicate facts.
        starts = [edge for edge in self.edges if edge[0] == self.start]
        if self.rule == "first":
            starts = starts[:1]
        for walk in product(starts, *[self.edges] * (self.steps - 1)):
            if any(left[1] != right[0] for left, right in zip(walk, walk[1:])):
                continue
            last = walk[-1][1]
            if self.rule == "cycle" and last != self.start:
                continue
            if self.rule == "no_return" and any(a == last and b == self.start for a, b, _ in self.edges):
                continue
            path = ",".join([self.start, *(b for _, b, _ in walk)])
            yield f"X=path({path}) Y={sum(w for _, _, w in walk)}"
        yield "end"


class FactProgram:
    """Each fact supplies one possible input to the generated predicate."""

    def source(self, name):
        predicate = "sample_" + name
        lines = [":- dynamic(journal/1)."]
        lines.extend(f"{predicate}({self.arguments(fact)})." for fact in self.facts)
        lines.append(f"{name}(X, Y) :-\n    " + self.body(predicate) + ".")
        return "\n".join(lines) + "\n"


@dataclass(frozen=True)
class Unification(FactProgram):
    facts: tuple[tuple[str, str, str, str], ...]
    single: int
    rule = "unification"

    def arguments(self, fact):
        tag, a, b, c = fact
        return f"node({a}, {tag}({b}, {c}))"

    def body(self, predicate):
        pattern = ["X", "X", "X"]
        pattern[self.single] = "Y"
        return f"{predicate}(Term),\n    Term = {self.arguments(('pair', *pattern))}"

    def events(self):
        # A repeated variable imposes equality at two positions, even across a nested functor.
        for tag, *values in self.facts:
            other = values.pop(self.single)
            if tag == "pair" and values[0] == values[1]:
                yield f"X={values[0]} Y={other}"
        yield "end"


@dataclass(frozen=True)
class Sharing(FactProgram):
    facts: tuple[tuple[str, str], ...]
    rule = "sharing"

    def arguments(self, fact):
        operation, pattern = fact
        variables = [v if pattern.count(v) > 1 else "_" for v in pattern]
        return f"{operation}, triple({', '.join(variables)})"

    def body(self, predicate):
        return (f"{predicate}(Op, triple(A, B, C)),\n"
                "    X = node(A, pair(B, C)),\n"
                "    (Op == copy -> copy_term(view(C, A, B), Y) ; Op == keep, Y = view(C, A, B))")

    def events(self):
        for operation, pattern in self.facts:
            if operation == "skip":
                continue
            # Number equivalence classes in traversal order. Copies keep internal aliases
            # but have a disjoint variable namespace, even if X and Y have the same shape.
            labels = {}

            def label(scope, var):
                return "$" + str(labels.setdefault((scope, var), len(labels)))

            a, b, c = [label("keep", v) for v in pattern]
            view = ",".join(label(operation, v) for v in (pattern[2], pattern[0], pattern[1]))
            yield f"X=node({a},pair({b},{c})) Y=view({view})"
        yield "end"


@dataclass(frozen=True)
class Backtracking(FactProgram):
    facts: tuple[int, ...]
    rule = "backtracking"

    def arguments(self, fact):
        return str(fact)

    def body(self, predicate):
        return (f"{predicate}(A), A =\\= 0,\n"
                "    ( X = stale, Y = leaked, fail\n"
                f"    ; {predicate}(B), A * B < 0, X = pair(A, B), (Y = left ; Y = right)\n"
                "    ; var(X), var(Y), X = done, Y = A )")

    def events(self):
        for a in self.facts:
            if not a:
                continue
            for b in self.facts:
                if a < 0 < b or b < 0 < a:
                    yield f"X=pair({a},{b}) Y=left"
                    yield f"X=pair({a},{b}) Y=right"
            yield f"X=done Y={a}"
        yield "end"


@dataclass(frozen=True)
class Arithmetic(FactProgram):
    facts: tuple[tuple[int, int], ...]
    rule = "arithmetic"

    def arguments(self, fact):
        return f"{fact[0]}, {fact[1]}"

    def body(self, predicate):
        return (f"{predicate}(A, B), X = input(A, B),\n"
                "    Q is A // B, R is A rem B, M is A mod B, Y = result(Q, R, M)")

    def events(self):
        for a, b in self.facts:
            if not b:
                yield "throw error(evaluation_error(zero_divisor),$0)"
                break
            # // truncates towards zero. Python % follows the divisor, as does Prolog mod.
            magnitude = abs(a) // abs(b)
            quotient = -magnitude if (a < 0) != (b < 0) else magnitude
            yield f"X=input({a},{b}) Y=result({quotient},{a - b * quotient},{a % b})"
        yield "end"


@dataclass(frozen=True)
class Database(FactProgram):
    facts: tuple[tuple[str, str], ...]
    drain: bool
    rule = "database"

    def arguments(self, fact):
        return ", ".join(fact)

    def body(self, predicate):
        # Backtrack through the input facts once, then resume a journal call across an edit.
        final = ("retract(journal(Y)), X = removed, assertz(journal(redo(Y)))" if self.drain
                 else "assertz(journal(raised)), throw(stop)")
        return f"""assertz(journal(anchor)), assertz(journal(old)),
    ( {predicate}(Op, V),
      ( Op == front -> asserta(journal(V))
      ; Op == back -> assertz(journal(V))
      ; retract(journal(V)) -> true
      ; fail ),
      X = step(Op, V), journal(Y)
    ; journal(Y),
      (Y == anchor -> retract(journal(old)), assertz(journal(new)) ; true),
      X = active
    ; X = fresh, journal(Y)
    ; X = discarded, asserta(journal(failed)), fail
    ; catch((X = discarded, assertz(journal(saved)), throw(ball)), ball,
            (var(X), X = caught, journal(Y)))
    ; {final} )"""

    def events(self):
        journal = ["anchor", "old"]
        for op, value in self.facts:
            if op == "front":
                journal.insert(0, value)
            elif op == "back":
                journal.append(value)
            elif value in journal:
                journal.remove(value)  # Only the first matching occurrence is committed.
            else:
                continue
            for entry in journal:
                yield f"X=step({op},{value}) Y={entry}"

        # The active call retains its entry view even after removing a future answer.
        for entry in journal.copy():
            if entry == "anchor":
                journal.remove("old")
                journal.append("new")
            yield f"X=active Y={entry}"
        for entry in journal:
            yield f"X=fresh Y={entry}"
        journal.insert(0, "failed")
        journal.append("saved")
        for entry in journal:
            yield f"X=caught Y={entry}"
        if self.drain:
            # A single retract/1 call visits only its original clauses on redo.
            for entry in journal.copy():
                journal.pop(0)
                journal.append(f"redo({entry})")
                yield f"X=removed Y={entry}"
        else:
            journal.append("raised")
            yield "throw stop"
        yield "end"
        for entry in journal:
            yield f"db {entry}"


@dataclass(frozen=True)
class Control:
    facts: tuple[tuple[str, str], ...]
    variable_goal: bool
    relay: bool
    escape: bool
    rule = "control"

    def source(self, name):
        pick = "sample_" + name
        scope = "scope_" + name
        lines = [":- dynamic(journal/1)."]
        lines.extend(f"{pick}({kind}, {value})." for kind, value in self.facts)
        goal = "((B = kept ; B = lost), !, (Y = left ; Y = right))"
        invoke = f"Goal = {goal}, call(Goal)" if self.variable_goal else f"call({goal})"
        inner = "packet(T), throw(relay(T))" if self.relay else "other, X = wrong"
        outer = "relay(R)" if self.relay else "packet(R)"
        tail = "\n    ; \\+ throw(escaped(token))\n    ; X = unreachable, Y = wrong" if self.escape else ""
        lines.append(f"""{scope}(A, B) :-
    ( {pick}(pick, A), !, (B = left ; (B = right ; B = left))
    ; A = leaked, B = branch ).
{scope}(leaked, clause).
{name}(X, Y) :-
    ( {scope}(A, Y), X = direct(A)
    ; {pick}(pick, C), {invoke}, X = meta(C, B)
    ; {pick}(pick, D), once(({pick}(pick, E), E \\== D)),
      X = first(D), (Y = E ; Y = again)
    ; {pick}(pick, F), \\+ ({pick}(deny, F) ; (X = discarded, fail)),
      var(X), X = allowed, Y = F
    ; catch(catch(( X = before, Y = ok
                  ; X = discarded, Y = bound, throw(packet(token))
                  ; X = unreachable, Y = wrong ),
                  {inner}),
            {outer}, (var(X), var(Y), X = recovered(R), (Y = left ; Y = right)))
    ; X = outside, Y = ok{tail} ).""")
        return "\n".join(lines) + "\n"

    def events(self):
        picks = [value for kind, value in self.facts if kind == "pick"]
        denied = {value for kind, value in self.facts if kind == "deny"}
        # A direct cut commits to the first pick, leaving all choices to its right.
        if picks:
            for side in ("left", "right", "left"):
                yield f"X=direct({picks[0]}) Y={side}"
        else:
            yield "X=direct(leaked) Y=branch"
            yield "X=direct(leaked) Y=clause"
        for value in picks:
            for side in ("left", "right"):
                yield f"X=meta({value},kept) Y={side}"
        for value in picks:
            first = next((other for other in picks if other != value), None)
            if first is not None:
                yield f"X=first({value}) Y={first}"
                yield f"X=first({value}) Y=again"
        for value in picks:
            if value not in denied:
                yield f"X=allowed Y={value}"
        # Both routes deliver the token to the outer handler after one ordinary answer.
        yield "X=before Y=ok"
        yield "X=recovered(token) Y=left"
        yield "X=recovered(token) Y=right"
        yield "X=outside Y=ok"
        if self.escape:
            yield "throw escaped(token)"
        yield "end"


def list_term(items):
    """Use the differential host's canonical term notation for [] and ./2."""
    tail = '"[]"'
    for item in reversed(list(items)):
        tail = f'"."({item},{tail})'
    return tail


@dataclass(frozen=True)
class Collection(FactProgram):
    facts: tuple[tuple[str, str, int | str], ...]
    rule = "collection"

    def arguments(self, fact):
        return ", ".join(map(str, fact))

    def body(self, predicate):
        return f"""( X = all, findall(V, {predicate}(keep, _, V), Y)
    ; X = copies, findall(copy(V, Z, Z), {predicate}(keep, _, V), Y)
    ; bagof(V, {predicate}(keep, K, V), Y), X = bag(K)
    ; setof(V, {predicate}(keep, K, V), Y), X = set(K)
    ; X = bag_all, bagof(V, K^{predicate}(keep, K, V), Y)
    ; X = set_all, setof(V, K^{predicate}(keep, K, V), Y)
    ; X = empty, findall(V, {predicate}(keep, absent, V), Y)
    ; X = empty_bag, bagof(V, {predicate}(keep, absent, V), Y)
    ; X = empty_set, setof(V, {predicate}(keep, absent, V), Y)
    ; X = sorted, findall(V, {predicate}(keep, _, V), L), sort(L, Y)
    ; X = keys, findall(K-V, {predicate}(keep, K, V), Pairs), keysort(Pairs, Y)
    ; X = msort, findall(V, {predicate}(keep, _, V), L),
      catch(call(msort(L, Y)), error(existence_error(procedure, msort/2), _), Y = unavailable) )"""

    def events(self):
        # The generated domain contains only integers and lowercase ASCII atoms.
        def ordered(values):
            return sorted(values, key=lambda value: (isinstance(value, str), value))

        rows = [(key, value) for kind, key, value in self.facts if kind == "keep"]
        values = [value for _, value in rows]
        yield f"X=all Y={list_term(values)}"
        copies = (f"copy({value},${i},${i})" for i, value in enumerate(values))
        yield f"X=copies Y={list_term(copies)}"
        groups = {}
        for key, value in rows:
            groups.setdefault(key, []).append(value)
        for key in sorted(groups):
            yield f"X=bag({key}) Y={list_term(groups[key])}"
        for key in sorted(groups):
            yield f"X=set({key}) Y={list_term(ordered(set(groups[key])))}"
        unique = list_term(ordered(set(values)))
        if values:
            yield f"X=bag_all Y={list_term(values)}"
            yield f"X=set_all Y={unique}"
        yield f"X=empty Y={list_term([])}"
        yield f"X=sorted Y={unique}"
        # Rebuild equal-key runs in encounter order, without comparing the values.
        pairs = (f'"-"({key},{value})' for key in sorted(groups) for value in groups[key])
        yield f"X=keys Y={list_term(pairs)}"
        yield "StrictIso X=msort Y=unavailable"
        yield f"Modern X=msort Y={list_term(ordered(values))}"
        yield "end"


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


@dataclass(frozen=True)
class Terms(FactProgram):
    facts: tuple[tuple[str, int | str | tuple, int | str | tuple], ...]
    rule = "terms"

    def arguments(self, fact):
        kind, term, peer = fact
        return f"{kind}, {term_text(term)}, {term_text(peer)}"

    def body(self, predicate):
        return f"""( {predicate}(keep, T, U), functor(T, F, N),
      ( X = shape(T), Y = info(F, N)
      ; X = skeleton(T), functor(Y, F, N)
      ; compound(T), (I = 0 ; I = 1 ; I = 2 ; I = 3 ; I = 4),
        arg(I, T, Y), X = argument(T, I)
      ; X = parts(T), T =.. Y
      ; T =.. Parts, Y =.. Parts, Y == T, X = rebuilt(T)
      ; X = variables(T), term_variables(T, Y)
      ; copy_term(T, Y), (T == Y -> X = identical(T) ; T \\== Y, X = fresh(T))
      ; X = order(T, U), compare(Rel, T, U),
        ( Rel == (<) -> T @< U, Y = less
        ; Rel == (=) -> T == U, Y = equal
        ; Rel == (>), T @> U, Y = greater ) )
    ; V @< 0.5, 0.5 @< 1, 1 @< alpha, alpha @< nest(1), var(V),
      X = ranks, Y = ordered )"""

    def events(self):
        for kind, term, peer in self.facts:
            if kind != "keep":
                continue
            labels = {}
            original = term_text(term, labels)
            name, *args = term if isinstance(term, tuple) else (term,)
            yield f"X=shape({original}) Y=info({name},{len(args)})"
            # The output skeleton has one distinct, unbound slot per argument.
            slots = ["$" + str(len(labels) + i) for i in range(len(args))]
            skeleton = term_text((name, *slots)) if args else original
            yield f"X=skeleton({original}) Y={skeleton}"
            values = [term_text(arg, labels) for arg in args]
            for index, value in enumerate(values, 1):
                yield f"X=argument({original},{index}) Y={value}"
            yield f"X=parts({original}) Y={list_term([name, *values])}"
            yield f"X=rebuilt({original}) Y={original}"
            yield f"X=variables({original}) Y={list_term(labels.values())}"
            copied = {var: "$" + str(len(labels) + i) for i, var in enumerate(labels)}
            identity = "fresh" if labels else "identical"
            yield f"X={identity}({original}) Y={term_text(term, copied)}"
            # Non-ground peers reuse the very same variables. No variable-age assumption.
            relation = "equal"
            if term != peer:
                relation = "less" if ground_order_key(term) < ground_order_key(peer) else "greater"
            yield f"X=order({original},{term_text(peer, labels)}) Y={relation}"
        yield "X=ranks Y=ordered"
        yield "end"


def mode_events(answers, mode):
    """Resolve the mode-specific lines of a saved oracle without regenerating the program."""
    result = []
    for answer in answers:
        tag, _, event = answer.partition(" ")
        if tag not in ("StrictIso", "Modern"):
            result.append(answer)
        elif tag == mode:
            result.append(event)
    return result


@dataclass(frozen=True)
class RoundTrip(FactProgram):
    # Input spelling, expected value (atom or syntax tree), ignore_ops.
    facts: tuple[tuple[str, str | tuple | None, bool], ...]
    rule = "roundtrip"

    def arguments(self, fact):
        source, value, canonical = fact
        kind = "skip" if value is None else "atom" if isinstance(value, str) else "tree"
        codes = ",".join(str(ord(c)) for c in source)
        return f"{kind}, [{codes}], {str(canonical).lower()}"

    def body(self, predicate):
        # Feed source as data so the compiler cannot pre-parse the test expression.
        return f"""{predicate}(Kind, Codes, Canonical), Kind \\= skip,
    atom_codes(Source, Codes),
    write_term(user_output, Source, [quoted(false)]), put_char(user_output, '.'), nl(user_output),
    read_term(user_input, First, [variable_names(Names)]),
    write_term(user_output, First, [quoted(true), ignore_ops(Canonical), variable_names(Names)]),
    put_char(user_output, '.'), nl(user_output),
    read_term(user_input, Second, []),
    ( Kind == atom -> atom_codes(First, X), atom_codes(Second, Y)
    ; X = First, Y = Second )"""

    def events(self):
        for _, value, _ in self.facts:
            if value is None:
                continue
            if isinstance(value, str):
                first = second = list_term(map(ord, value))
            else:
                labels = {}
                first = term_text(value, labels)
                # The second parse preserves aliases but allocates fresh variables.
                fresh = {key: f"${i}" for i, key in enumerate(labels, len(labels))}
                second = term_text(value, fresh)
            yield f"X={first} Y={second}"
        yield "end"


@dataclass(frozen=True)
class Malformed:
    kind: str
    before: str
    token: str
    after: str
    diagnostic: str
    next_atom: str = ""

    @property
    def text(self):
        return self.before + self.token + self.after

    def source_errors(self):
        # The input templates use ASCII and LF. A missing full stop points just past the text.
        def error(code, prefix, token):
            line = prefix.count("\n") + 1
            column = len(prefix) - prefix.rfind("\n")
            return f"Error({code},syntax.pl,{len(prefix)},{len(token)},{line},{column})"

        yield error(self.diagnostic, self.before, self.token)
        if self.kind == "quote":
            yield error("DPL0005", self.text, "")


@dataclass(frozen=True)
class Syntax(FactProgram):
    facts: tuple[Malformed, ...]
    rule = "syntax"

    def arguments(self, fact):
        return f"{fact.kind}, [{','.join(str(ord(c)) for c in fact.text)}]"

    def body(self, predicate):
        # X also gives the host the original text to parse as a complete source file.
        return f"""{predicate}(Kind, Codes), Kind \\= skip,
    atom_codes(X, Codes), write_term(user_output, X, [quoted(false)]),
    catch((read_term(user_input, Term, []), Status = accepted(Term)),
          error(syntax_error(Reason), _), Status = rejected(Reason)),
    read_term(user_input, Next, []), read_term(user_input, End, []),
    Y = stream(Kind, Status, Next, End)"""

    def events(self):
        for fact in self.facts:
            if fact.kind == "skip":
                continue
            errors = ",".join(fact.source_errors())
            # A second top-level token violates the single-term stream grammar.
            if not fact.next_atom:
                reason = "unexpected_end_of_file"
            else:
                reason = '"DPL0003"' if fact.kind == "adjacent" else f'"{fact.diagnostic}"'
            following = fact.next_atom or "end_of_file"
            yield (f"X=source([{errors}],[{fact.next_atom}]) "
                   f"Y=stream({fact.kind},rejected({reason}),{following},end_of_file)")
        yield "end"


@dataclass(frozen=True)
class Exceptions(FactProgram):
    facts: tuple[tuple[str, str, bool], ...]
    cut_goal: bool
    cut_handler: bool
    rule = "exceptions"

    def arguments(self, fact):
        kind, token, shared = fact
        pair = "pair(A, A)" if shared else "pair(_, _)"
        return f"{kind}, {token}, {pair}"

    def body(self, predicate):
        goal_cut = "!, " if self.cut_goal else ""
        handler_cut = "!, " if self.cut_handler else ""
        return f"""{predicate}(Kind, Token, Original),
    ( Kind == cut ->
        catch(((P = left ; P = right), {goal_cut}X = goal(Token, P), (Y = one ; Y = two)),
              _, fail)
    ; Kind == closed ->
        catch((catch(true, late(_), fail), throw(late(Token))),
              late(L), (X = closed(L), Y = outside))
    ; Kind == escape ->
        (throw(escaped(Token, Original)) ; X = unreachable, Y = wrong)
    ; (Kind == bypass -> Tag = pass ; Tag = hit),
      catch(
        ( Middle = kept,
          catch(
            ( Kind \\== failed, X = before(Kind), Y = Token
            ; Scratch = saved(Token), X = discarded, Y = bound,
              throw(packet(Scratch, Original, Tag))
            ; X = unreachable, Y = wrong ),
            packet(Captured, Payload, hit),
            ( Middle == kept, var(Scratch), var(X), var(Y),
              ( Kind == failed -> fail
              ; Kind == relay ->
                  ( X = handler(Token), Y = ready
                  ; Scratch = again, throw(packet(Captured, Payload, hit)) )
              ; (Side = left ; Side = right), {handler_cut}X = inner(Captured, Original, Side),
                (Y = recovered(Payload, one) ; Y = recovered(Payload, two)) ) ) ) ),
        packet(Value, Copy, Route),
        ( var(Middle), var(Scratch), var(Captured), var(Payload), var(X), var(Y),
          X = outer(Kind, Original), Y = recovered(Value, Copy, Route) ) ) )"""

    def events(self):
        for kind, token, shared in self.facts:
            original, copy = ("pair($0,$0)", "pair($1,$1)") if shared else ("pair($0,$1)", "pair($2,$3)")
            if kind == "escape":
                yield f"throw escaped({token},{original})"
                break
            if kind == "failed":
                # Failing recovery neither retries the protected goal nor propagates the ball.
                continue
            if kind == "cut":
                for side in ("left",) if self.cut_goal else ("left", "right"):
                    for step in ("one", "two"):
                        yield f"X=goal({token},{side}) Y={step}"
            elif kind == "closed":
                yield f"X=closed({token}) Y=outside"
            else:
                yield f"X=before({kind}) Y={token}"
                if kind == "inner":
                    for side in ("left",) if self.cut_handler else ("left", "right"):
                        for step in ("one", "two"):
                            yield f"X=inner(saved({token}),{original},{side}) Y=recovered({copy},{step})"
                else:
                    if kind == "relay":
                        yield f"X=handler({token}) Y=ready"
                    route = "hit" if kind == "relay" else "pass"
                    yield f"X=outer({kind},{original}) Y=recovered(saved({token}),{copy},{route})"
        yield "end"


@dataclass(frozen=True)
class Streams(FactProgram):
    facts: tuple[tuple[str, str, int, int, int, int], ...]
    rule = "streams"

    def arguments(self, fact):
        return ", ".join(map(str, fact))

    def body(self, predicate):
        return f"""read(user_input, PathCodes), atom_codes(Path, PathCodes),
    {predicate}(Kind, Action, A, B, C, D),
    ( Kind == closed ->
        catch(get_code(probe_in, X), error(existence_error(stream, probe_in), _), fail),
        Y = leaked
    ; open(Path, write, W, [type(Kind), alias(probe_out)]),
      catch(get_code(probe_out, _), error(Direction, _), true),
      ( Kind == text ->
          catch(put_byte(probe_out, 7), error(WriteType, _), true),
          put_code(W, A), char_code(Char, B), put_char(W, Char), put_code(W, C)
      ; catch(put_code(probe_out, 7), error(WriteType, _), true),
        put_byte(W, A), put_byte(W, B), put_byte(W, C) ),
      close(W),
      ( Kind == binary ->
          open(Path, read, Bad),
          catch(get_code(Bad, _), error(Encoding, _), true), close(Bad)
      ; Encoding = valid ),
      open(Path, read, R, [type(Kind), eof_action(Action), alias(probe_in)]),
      catch(put_code(probe_in, 7), error(Output, _), true),
      ( Kind == text ->
          catch(get_byte(probe_in, _), error(ReadType, _), true),
          peek_code(R, P), get_code(R, First), peek_char(R, Q), char_code(Q, Peek),
          get_char(R, H), char_code(H, Second), get_code(R, Third)
      ; catch(get_code(probe_in, _), error(ReadType, _), true),
        peek_byte(R, P), get_byte(R, First), peek_byte(R, Peek),
        get_byte(R, Second), get_byte(R, Third) ),
      (Kind == text -> peek_code(R, Marker) ; peek_byte(R, Marker)),
      stream_property(R, end_of_stream(At)),
      (Kind == text -> get_code(R, Eof) ; get_byte(R, Eof)),
      stream_property(R, end_of_stream(Past)),
      ( Action == reset ->
          open(Path, append, Extra, [type(Kind)]),
          (Kind == text -> put_code(Extra, D) ; put_byte(Extra, D)), close(Extra)
      ; true ),
      catch((Kind == text -> get_code(probe_in, Again) ; get_byte(probe_in, Again)),
            error(Reason, _), Again = Reason),
      stream_property(R, end_of_stream(Last)), close(R),
      X = io(Kind, Action, values(P, First, Peek, Second, Third), eof(Marker, At, Eof, Past, Again, Last)),
      Y = checks(Direction, WriteType, Output, ReadType, Encoding) )"""

    def events(self):
        for kind, action, a, b, c, d in self.facts:
            if kind == "closed":
                # The alias has expired. Its existence error is caught and the branch fails.
                continue
            values = [a, b, c]
            if action == "reset":
                values.append(d)
                again, last = d, "at"
            elif action == "error":
                again, last = "permission_error(input,past_end_of_stream,probe_in)", "past"
            else:
                again, last = -1, "past"
            if kind == "text":
                data = "".join(map(chr, values)).encode("utf-8")
                encoding = "valid"
            else:
                # The first byte is never a legal UTF-8 lead byte.
                data = bytes(values)
                encoding = "representation_error(character)"
            yield "bytes " + data.hex().upper()
            yield (f"X=io({kind},{action},values({a},{a},{b},{b},{c}),eof(-1,at,-1,past,{again},{last})) "
                   f"Y=checks(permission_error(input,stream,probe_out),permission_error(output,{kind}_stream,probe_out),"
                   f"permission_error(output,stream,probe_in),permission_error(input,{kind}_stream,probe_in),{encoding})")
        yield "end"


@dataclass(frozen=True)
class Positions(FactProgram):
    facts: tuple[tuple[str, str, int, int, int, int], ...]
    rule = "positions"

    def arguments(self, fact):
        return ", ".join(map(str, fact))

    def body(self, predicate):
        return f"""read(user_input, PathCodes), atom_codes(Path, PathCodes),
    {predicate}(Kind, Slot, A, B, C, D),
    ( Kind == fixed ->
        open(Path, write, F, [alias(fixed), reposition(false)]),
        ( stream_property(F, position(Pos)),
          catch((set_stream_position(fixed, Pos), Status = allowed),
                error(permission_error(reposition, stream, fixed), _), Status = denied)
          -> true ; Status = failed ),
        close(F), Status \\== denied, X = fixed, Y = Status
    ; open(Path, write, W, [type(Kind), reposition(true)]),
      (Kind == text -> put_code(W, A) ; put_byte(W, A)),
      stream_property(W, position(WritePos)),
      ( Kind == text -> put_code(W, B), put_code(W, C)
      ; put_byte(W, B), put_byte(W, C) ),
      set_stream_position(W, WritePos),
      (Kind == text -> put_code(W, D) ; put_byte(W, D)), close(W),
      open(Path, read, R, [type(Kind), reposition(true), eof_action(error)]),
      stream_property(R, position(Start)),
      (Kind == text -> get_code(R, First) ; get_byte(R, First)),
      (Kind == text -> peek_code(R, Peek) ; peek_byte(R, Peek)),
      stream_property(R, position(Middle)),
      (Kind == text -> get_code(R, Second) ; get_byte(R, Second)),
      stream_property(R, position(Last)),
      (Kind == text -> get_code(R, Third) ; get_byte(R, Third)),
      stream_property(R, position(Finish)),
      (Kind == text -> get_code(R, Eof) ; get_byte(R, Eof)),
      stream_property(R, end_of_stream(Past)), stream_property(R, position(Beyond)),
      (Slot == start -> Saved = Start ; Slot == middle -> Saved = Middle ; Saved = Last),
      set_stream_position(R, Saved), stream_property(R, end_of_stream(Ready)),
      (Kind == text -> get_code(R, Once) ; get_byte(R, Once)),
      set_stream_position(R, Start),
      (Kind == text -> peek_code(R, Pending) ; peek_byte(R, Pending)),
      set_stream_position(R, Saved),
      (Kind == text -> get_code(R, Twice) ; get_byte(R, Twice)),
      set_stream_position(R, Finish),
      (Kind == text -> get_code(R, AtEnd) ; get_byte(R, AtEnd)),
      set_stream_position(R, Beyond),
      (Kind == text -> get_code(R, Again) ; get_byte(R, Again)), close(R),
      X = file(Kind, Slot, values(First, Peek, Second, Third)),
      Y = restored(Once, Pending, Twice, eof(Eof, Past, Ready, AtEnd, Again)) )"""

    def events(self):
        for kind, slot, a, _, c, d in self.facts:
            if kind == "fixed":
                # Only the expected permission error suppresses this answer.
                continue
            # The replacement has the same encoded width as the original middle unit.
            units = (a, d, c)
            data = "".join(map(chr, units)).encode("utf-8") if kind == "text" else bytes(units)
            selected = units[("start", "middle", "last").index(slot)]
            yield "bytes " + data.hex().upper()
            yield (f"X=file({kind},{slot},values({a},{d},{d},{c})) "
                   f"Y=restored({selected},{a},{selected},eof(-1,past,not,-1,-1))")
        yield "end"


@dataclass(frozen=True)
class Redirection(FactProgram):
    facts: tuple[tuple[str, str, int, int, int, int], ...]
    rule = "redirection"

    def arguments(self, fact):
        return ", ".join(map(str, fact))

    def body(self, predicate):
        return f"""read(user_input, PathCodes), atom_codes(Path, PathCodes),
    current_input(In), current_output(Out),
    {predicate}(Kind, Route, A, B, C, Marker),
    ( Kind == closed ->
        ( catch((set_input(channel), Status = accepted),
                error(existence_error(stream, channel), _), Status = missing)
          -> true ; Status = failed ),
        Status \\== missing, X = closed, Y = Status
    ; open(Path, write, W, [type(Kind), alias(channel)]),
      stream_property(W, alias(channel)),
      (Route == direct -> Writer = W ; Writer = channel),
      ( catch((set_output(Writer),
               (Kind == text -> put_code(A) ; put_byte(A)),
               (Route == caught -> throw(wrote(A)) ; Route == redo -> fail ; Sent = direct)),
              wrote(V), Sent = caught(V))
        -> true ; Route == redo, Sent = redo ),
      current_output(W), current_input(In),
      catch(open(Path, read, _, [alias(channel)]), error(Duplicate, _), true),
      catch(set_input(channel), error(WrongIn, _), true),
      current_input(In),
      (Kind == text -> put_code(B), put_code(C) ; put_byte(B), put_byte(C)),
      (Route == direct -> close(channel) ; close(W)),
      current_output(Out), put_code(Marker),
      open(Path, read, R, [type(Kind), alias(channel)]),
      stream_property(R, alias(channel)), R \\== W,
      catch(set_output(W), error(existence_error(stream, W), _), Stale = expired),
      (Route == direct -> Reader = R ; Reader = channel),
      ( catch((set_input(Reader),
               (Kind == text -> get_code(First) ; get_byte(First)),
               (Route == caught -> throw(reading(First)) ; Route == redo -> fail ; Got = direct(First))),
              reading(Value), Got = caught(Value))
        -> true ; Route == redo, Got = redo ),
      current_input(R), current_output(Out),
      catch(set_output(channel), error(WrongOut, _), true),
      current_output(Out),
      (Kind == text -> get_code(Second), get_code(Third) ; get_byte(Second), get_byte(Third)),
      (Route == direct -> close(channel) ; close(R)),
      current_input(In), current_output(Out),
      X = redirected(Kind, Sent, Got, Second, Third),
      Y = checks(Duplicate, WrongIn, WrongOut, Stale) )"""

    def events(self):
        for kind, route, a, b, c, marker in self.facts:
            if kind == "closed":
                # The previous reader released its alias. Only the existence error is silent.
                continue
            data = "".join(map(chr, (a, b, c))).encode("utf-8") if kind == "text" else bytes((a, b, c))
            # Backtracking undoes the binding of First, but leaves the stream advanced.
            sent = f"caught({a})" if route == "caught" else route
            got = "redo" if route == "redo" else f"{route}({a})"
            yield "out " + chr(marker)
            yield "bytes " + data.hex().upper()
            yield (f"X=redirected({kind},{sent},{got},{b},{c}) "
                   "Y=checks(permission_error(open,source_sink,alias(channel)),"
                   "permission_error(input,stream,channel),permission_error(output,stream,channel),expired)")
        yield "end"


@dataclass(frozen=True)
class FileTerm:
    kind: str
    layout: str
    label: str
    pattern: str

    @property
    def separator(self):
        gap = " /* . */ " if self.layout == "inline" else " % ignored.\n"
        malformed = {"argument": "bad(a b)", "tail": "bad([a|])", "priority": r"X = \+ ;(a,b)"}
        return "." + gap + malformed[self.kind] + "." + gap


@dataclass(frozen=True)
class FileTerms(FactProgram):
    facts: tuple[FileTerm, ...]
    rule = "fileterms"

    def arguments(self, fact):
        if fact.kind == "invalid":
            return "invalid, [], [], none, _, _"

        def codes(text):
            return "[" + ",".join(str(ord(c)) for c in text) + "]"

        triple = "triple(" + ",".join(fact.pattern) + ")"
        return f"{fact.kind}, {codes(fact.label)}, {codes(fact.separator)}, {triple}, A, B"

    def body(self, predicate):
        return f"""read(user_input, PathCodes), atom_codes(Path, PathCodes),
    {predicate}(Kind, Codes, Between, Triple, A, B),
    open(Path, write, W),
    ( Kind == invalid ->
        write_term(W, intact, []), put_code(W, 46), put_code(W, 10), close(W),
        open(Path, read, R),
        ( catch((read_term(R, _, [bad]), Status = accepted),
                error(domain_error(read_option, bad), _), Status = rejected)
          -> true ; Status = failed ),
        read_term(R, After, []), close(R),
        (Status == rejected, After == intact -> fail ; X = invalid, Y = check(Status, After))
    ; atom_codes(Label, Codes), atom_codes(Middle, Between),
      Options = [quoted(true), variable_names(['Left'=A, 'Right'=B])],
      write_term(W, row(Label, Triple), Options),
      write_term(W, Middle, [quoted(false)]),
      write_term(W, tail(B, A, B), Options), put_code(W, 46), put_code(W, 10), close(W),
      open(Path, read, R),
      read_term(R, row(Seen, Values),
                [variable_names([N1=V1, N2=V2]), variables([P1, P2]), singletons([Name=Only])]),
      atom_codes(Seen, ReadCodes),
      catch((read_term(R, Bad, []), Status = accepted(Bad)),
            error(syntax_error(Reason), _), Status = rejected(Reason)),
      stream_property(R, position(Resume)),
      read_term(R, Next, []),
      read_term(R, End, [variables([]), variable_names([]), singletons([])]),
      set_stream_position(R, Resume), read_term(R, Again, []), close(R),
      X = row(ReadCodes, Values, names(N1, V1, N2, V2), vars(P1, P2), single(Name, Only)),
      Y = recovery(Kind, Status, Next, End, Again) )"""

    def events(self):
        for fact in self.facts:
            if fact.kind == "invalid":
                # Rejecting an unknown read option must leave the first term untouched.
                continue
            names = ["Left" if symbol == "A" else "Right" for symbol in fact.pattern]
            row = f"row('{fact.label}',triple({','.join(names)}))"
            text = row + fact.separator + "tail(Right,Left,Right).\n"
            yield "bytes " + text.encode("utf-8").hex().upper()
            # Each read has a new variable scope. Within it, use first occurrence order.
            first, second = dict.fromkeys(names)
            only = next(name for name in names if names.count(name) == 1)
            labels = {first: "$0", second: "$1"}
            triple = term_text(("triple", *names), labels)
            codes = list_term(map(ord, fact.label))
            reason = "DPL0004" if fact.kind == "priority" else "DPL0003"
            yield (f'X=row({codes},{triple},names("{first}",$0,"{second}",$1),vars($0,$1),'
                   f'single("{only}",{labels[only]})) Y=recovery({fact.kind},rejected("{reason}"),'
                   'tail($2,$3,$2),end_of_file,tail($4,$5,$4))')
        yield "end"


@dataclass(frozen=True)
class OperatorCase:
    name: str
    other: str
    priority: int
    alternate: int
    initial: str
    changed: str
    unary: str

    def expressions(self):
        if self.initial == "invalid":
            return ""
        op = self.name
        mixed = f"a {op} b {self.other} c"
        chain = f"a {op} b {op} c"
        if self.unary.startswith("f"):
            repeated, grouped = f"{op} {op} a", f"{op} ({op} a)"
        else:
            repeated, grouped = f"a {op} {op}", f"(a {op}) {op}"
        terms = [mixed, chain, mixed, chain, f"a {op} b", f"{op}(a,b)", repeated, grouped]
        return ". ".join(terms) + "."


@dataclass(frozen=True)
class Operators(FactProgram):
    facts: tuple[OperatorCase, ...]
    rule = "operators"

    def arguments(self, fact):
        # A quoted atom keeps the input opaque to the compiler without building a list per character.
        source = fact.expressions().replace("'", "''")
        return (f"{fact.name}, {fact.other}, {fact.priority}, {fact.alternate}, "
                f"{fact.initial}, {fact.changed}, {fact.unary}, '{source}'")

    def body(self, predicate):
        # Send one line as data. Each read must use the current table even for buffered text.
        return f"""{predicate}(Name, Other, P, Q, Initial, Changed, Unary, Source),
    ( Initial == invalid ->
        ( catch((op(P, xfx, [Name, ',']), Status = accepted),
                error(permission_error(modify, operator, ','), _), Status = rejected)
          -> true ; Status = failed ),
        (current_op(_, _, Name) -> State = installed ; State = absent),
        (Status == rejected, State == absent -> fail ; X = invalid, Y = check(Status, State))
    ; write_term(user_output, Source, [quoted(false)]), nl(user_output),
      op(P, Initial, Name), op(Q, xfx, Other),
      findall(def(D, T), current_op(D, T, Name), Before),
      read_term(user_input, Mixed, []),
      catch(read_term(user_input, Chain, []), error(syntax_error(_), _), Chain = syntax),
      op(Q, Changed, Name), op(P, xfx, Other),
      read_term(user_input, Swapped, []),
      catch(read_term(user_input, NewChain, []), error(syntax_error(_), _), NewChain = syntax),
      findall(def(Pri, Type, N),
              (current_op(Pri, Type, N), (N == Name ; N == Other),
               op(0, Changed, Name), op(0, xfx, Other)), Snapshot),
      \\+ current_op(_, _, Name), \\+ current_op(_, _, Other),
      catch(read_term(user_input, Removed, []), error(syntax_error(_), _), Removed = syntax),
      read_term(user_input, Functional, []),
      op(P, Unary, Name), current_op(P, Unary, Name),
      catch(read_term(user_input, Repeated, []), error(syntax_error(_), _), Repeated = syntax),
      read_term(user_input, Grouped, []),
      op(0, Unary, Name), \\+ current_op(_, _, Name),
      X = initial(Before, Mixed, Chain),
      Y = changed(Snapshot, Swapped, NewChain, Removed, Functional, unary(Unary, Repeated, Grouped)) )"""

    def events(self):
        for fact in self.facts:
            if fact.initial == "invalid":
                # The forbidden comma must reject the entire list without installing its first name.
                continue
            op, other = fact.name, fact.other
            p, q = fact.priority, fact.alternate

            def chain(spec):
                if spec == "yfx":
                    return f"{op}({op}(a,b),c)"
                if spec == "xfy":
                    return f"{op}(a,{op}(b,c))"
                return "syntax"

            # Smaller priorities bind more tightly. Exchanging the two flips the root.
            left, right = f"{other}({op}(a,b),c)", f"{op}(a,{other}(b,c))"
            mixed, swapped = (left, right) if p < q else (right, left)
            before = list_term([f"def({p},{fact.initial})"])
            # The enumeration started before either definition was removed.
            definitions = [(op, q, fact.changed), (other, p, "xfx")]
            snapshot = list_term(f"def({pri},{spec},{name})" for name, pri, spec in sorted(definitions))
            grouped = f"{op}({op}(a))"
            repeated = grouped if "y" in fact.unary else "syntax"
            yield (f"X=initial({before},{mixed},{chain(fact.initial)}) "
                   f"Y=changed({snapshot},{swapped},{chain(fact.changed)},syntax,{op}(a,b),"
                   f"unary({fact.unary},{repeated},{grouped}))")
        yield "end"


@dataclass(frozen=True)
class ReaderCase:
    initial: str
    changed: str
    source: str
    target: str
    replacement: str
    escape: str
    value: int
    scalar: int

    def expressions(self):
        if self.initial == "invalid":
            return ""
        c = self.source
        text = f'{c}{self.escape}{chr(self.scalar)}'
        row = f"""row({c},'{c}',0'{c},"{text}")."""
        return f'{row} {row} {c}. "\\d". {c}.'


@dataclass(frozen=True)
class ReaderFlags(FactProgram):
    facts: tuple[ReaderCase, ...]
    rule = "readerflags"

    def arguments(self, fact):
        # Preserve escape spelling until the runtime reader consumes the buffered line.
        line = fact.expressions().replace("\\", "\\\\").replace("'", "''")
        return (f"{fact.initial}, {fact.changed}, {fact.source}, {fact.target}, "
                f"{fact.replacement}, '{line}'")

    def body(self, predicate):
        return rf"""current_prolog_flag(double_quotes, Original), current_prolog_flag(char_conversion, Enabled),
    ( {predicate}(Initial, Changed, From, To, Replacement, Line),
      current_prolog_flag(double_quotes, Original), current_prolog_flag(char_conversion, Enabled),
      ( Initial == invalid ->
          ( catch((set_prolog_flag(double_quotes, strings), Status = accepted),
                  error(domain_error(flag_value, double_quotes+strings), _), Status = rejected)
            -> true ; Status = failed ),
          current_prolog_flag(double_quotes, After),
          (Status == rejected, After == Original -> fail ; X = invalid, Y = check(Status, After))
      ; write_term(user_output, Line, [quoted(false)]), nl(user_output),
        char_conversion(From, To), set_prolog_flag(char_conversion, on),
        set_prolog_flag(double_quotes, Initial), current_prolog_flag(double_quotes, Initial),
        read_term(user_input, row(On, Single, Literal, First), []),
        ( atom(First) -> Kind1 = atom, atom_codes(First, Codes1)
        ; First = [H1|_], integer(H1) -> Kind1 = codes, Codes1 = First
        ; Kind1 = chars, atom_chars(A1, First), atom_codes(A1, Codes1) ),
        set_prolog_flag(char_conversion, off), current_char_conversion(From, Saved),
        set_prolog_flag(double_quotes, Changed), current_prolog_flag(double_quotes, Changed),
        read_term(user_input, row(Off, Quoted, Number, Second), []),
        ( atom(Second) -> Kind2 = atom, atom_codes(Second, Codes2)
        ; Second = [H2|_], integer(H2) -> Kind2 = codes, Codes2 = Second
        ; Kind2 = chars, atom_chars(A2, Second), atom_codes(A2, Codes2) ),
        char_conversion(From, Replacement), set_prolog_flag(char_conversion, on),
        current_char_conversion(From, Replacement), read_term(user_input, Remapped, []),
        catch(read_term(user_input, Bad, []), error(syntax_error(_), _), Bad = syntax),
        char_conversion(From, From), \+ current_char_conversion(From, _),
        read_term(user_input, Identity, []),
        set_prolog_flag(double_quotes, Original), set_prolog_flag(char_conversion, Enabled),
        X = enabled(On, Single, Literal, Kind1, Codes1),
        Y = disabled(Off, Quoted, Number, Kind2, Codes2, mapping(Saved, Remapped, Bad, Identity)) )
    ; X = escapes, set_prolog_flag(double_quotes, codes),
      write_term(user_output, '"\\e". "\\u03BB". "\\U0001FA90".', [quoted(false)]), nl(user_output),
      catch(read_term(user_input, [E], []), error(syntax_error(_), _), E = syntax),
      catch(read_term(user_input, [U], []), error(syntax_error(_), _), U = syntax),
      catch(read_term(user_input, [Wide], []), error(syntax_error(_), _), Wide = syntax),
      set_prolog_flag(double_quotes, Original), Y = extensions(E, U, Wide) )"""

    def events(self):
        for fact in self.facts:
            if fact.initial == "invalid":
                # The invalid setting must raise the expected error and preserve the flag.
                continue
            c, n = fact.source, ord(fact.source)
            codes = list_term((n, fact.value, fact.scalar))
            yield (f"X=enabled({fact.target},{c},{n},{fact.initial},{codes}) "
                   f"Y=disabled({c},{c},{n},{fact.changed},{codes},"
                   f"mapping({fact.target},{fact.replacement},syntax,{c}))")
        yield "StrictIso X=escapes Y=extensions(syntax,syntax,syntax)"
        yield "Modern X=escapes Y=extensions(27,955,129680)"
        yield "end"


@dataclass(frozen=True)
class AtomCase:
    kind: str
    codes: tuple[int, ...]
    needle: tuple[int, ...] = ()


@dataclass(frozen=True)
class Atoms(FactProgram):
    facts: tuple[AtomCase, ...]
    rule = "atoms"

    def arguments(self, fact):
        return f"{fact.kind}, {list(fact.codes)}, {list(fact.needle)}"

    def body(self, predicate):
        return f"""{predicate}(Kind, Codes, Pattern),
    ( Kind == invalid ->
        ( catch((atom_codes(_, Codes), Status = accepted),
                error(representation_error(character_code), _), Status = rejected)
        -> true ; Status = failed ),
        ( Status == rejected -> fail ; X = invalid, Y = Status )
    ; atom_codes(Whole, Codes), atom_codes(Needle, Pattern),
      ( atom_length(Whole, N), atom_chars(Whole, Chars),
        findall(Ch, sub_atom(Whole, _, 1, _, Ch), Singles), Chars == Singles,
        atom_chars(Copy, Chars), Copy == Whole, atom_codes(Copy, Values),
        X = whole(Kind, N), Y = Values
      ; atom_concat(Left, Right, Whole),
        atom_concat(Left, Right, Joined), Joined == Whole,
        atom_concat(Left, Tail, Whole), Tail == Right,
        atom_concat(Head, Right, Whole), Head == Left,
        atom_codes(Left, Prefix), atom_codes(Right, Suffix),
        X = split(Kind, Prefix), Y = Suffix
      ; atom_concat(Half, Half, Whole), atom_codes(Half, H),
        X = half(Kind), Y = H
      ; sub_atom(Whole, Before, Size, After, Part), atom_codes(Part, Slice),
        X = slice(Kind, Before, Size, After), Y = Slice
      ; sub_atom(Whole, Start, Width, Rest, Needle),
        X = match(Kind), Y = at(Start, Width, Rest)
      ; sub_atom(Whole, Side, Len, Side, Center), atom_codes(Center, Middle),
        X = center(Kind, Side, Len), Y = Middle
      )
    )"""

    def events(self):
        # Slice the input's scalar values directly, including both empty endpoints.
        for fact in self.facts:
            if fact.kind == "invalid":
                continue
            kind, codes, needle = fact.kind, fact.codes, fact.needle
            n = len(codes)
            yield f"X=whole({kind},{n}) Y={list_term(codes)}"
            for cut in range(n + 1):
                yield f"X=split({kind},{list_term(codes[:cut])}) Y={list_term(codes[cut:])}"
            if codes[:n // 2] == codes[n // 2:]:
                yield f"X=half({kind}) Y={list_term(codes[:n // 2])}"
            for start in range(n + 1):
                for stop in range(start, n + 1):
                    yield f"X=slice({kind},{start},{stop - start},{n - stop}) Y={list_term(codes[start:stop])}"
            width = len(needle)
            for start in range(n - width + 1):
                if codes[start:start + width] == needle:
                    yield f"X=match({kind}) Y=at({start},{width},{n - start - width})"
            for side in range(n // 2 + 1):
                yield f"X=center({kind},{side},{n - 2 * side}) Y={list_term(codes[side:n - side])}"
        yield "end"


def generate(seed, family="walk"):
    # Same fixed 32-bit recurrence as the indexing fixtures. No global or runtime RNG state.
    state = seed

    def next_int(limit):
        nonlocal state
        state = (state * 1664525 + 1013904223) & MAX_SEED
        return (state >> 8) % limit

    if family == "unification":
        single = seed % 3
        terms = ("a", "b", "0", "-1", "box(a)", "box(b)", "pair(0,a)")
        i = next_int(len(terms))
        a, b = terms[i], terms[(i + 1 + next_int(len(terms) - 1)) % len(terms)]

        def match(x, y):
            values = [x, x]
            values.insert(single, y)
            return ("pair", *values)

        return Unification((("pair", a, "other", b), match(a, b), ("wrong", a, a, a),
                            match(b, a), match(a, b), match(b, b), match(f"box({a})", str(next_int(101) - 50))), single)

    if family == "sharing":
        shapes = ["AAA", "AAB", "ABA", "ABB", "ABC"]
        for i in range(len(shapes) - 1, 0, -1):
            j = next_int(i + 1)
            shapes[i], shapes[j] = shapes[j], shapes[i]
        facts = [("copy" if (seed + i) % 2 else "keep", shape) for i, shape in enumerate(shapes)]
        facts.insert(2, ("skip", "ABA"))
        return Sharing(tuple(facts))

    if family == "backtracking":
        a, b = 1 + next_int(9), -1 - next_int(9)
        return Backtracking((a, 0, b, next_int(19) - 9, (a, b)[seed % 2]))

    if family == "arithmetic":
        b = 2 + next_int(12)
        a = (1 + next_int(1000)) * b + 1 + next_int(b - 1)
        large = (1 << (54 + next_int(28))) + a
        last = (a, 0) if seed % 2 == 0 else (0, -b)
        return Arithmetic(((a, b), (-a, b), (a, -b), (-a, -b), (large, -b), last, (b, b)))

    if family == "database":
        def side():
            return ("front", "back")[next_int(2)]

        a, b, c = (f"v{3 * next_int(17) + i}" for i in range(3))
        end = side()
        # Separate duplicate values so removing the wrong occurrence is observable.
        edits = [(side(), a), (end, b), (end, a), ("take", a), (side(), c)]
        if seed % 4 >= 2:
            edits.append(("take", (b, c)[next_int(2)]))
        edits.insert(next_int(len(edits) + 1), ("take", "absent"))
        return Database(tuple(edits), drain=bool(seed % 2))

    if family == "control":
        values = [f"v{3 * next_int(17) + i}" for i in range(3)]
        denied = values[next_int(3)]
        values.insert(next_int(4), values[next_int(3)])
        facts = [("pick", value) for value in values]
        # Repeated denials have the same truth value under negation and can be reduced.
        for _ in range(2):
            facts.insert(next_int(len(facts) + 1), ("deny", denied))
        return Control(tuple(facts), variable_goal=bool(seed & 1), relay=bool(seed & 2), escape=bool(seed & 4))

    if family == "collection":
        high, low = 1 + next_int(100), -1 - next_int(100)
        atom = f"v{next_int(31)}"
        # Interleave two groups, duplicate a pair and leave equal keys out of value order.
        a, b = ("a", "b") if seed % 2 else ("b", "a")
        rows = [(a, high), (b, atom), (a, low), (b, low), (a, high)]
        if seed % 4 >= 2:
            rows.insert(next_int(6), ("c", next_int(10)))
        facts = [("keep", key, value) for key, value in rows]
        facts.insert(next_int(len(facts) + 1), ("skip", a, atom))
        return Collection(tuple(facts))

    if family == "terms":
        low, high = -1 - next_int(100), 1 + next_int(100)
        atom = f"v{next_int(31)}"
        a, b, c = ("ABC", "ABA", "ABB", "AAB", "AAA")[seed % 5]
        # Depth-first traversal sees the variables inside pair/2 before the shallow slot.
        shared = ("node", ("pair", b, a), c, ("leaf", a, b))
        pairs = [
            (low, high), (atom, low),
            (("z", high), ("a", low, low)),
            (("f", high, atom), ("g", low, atom)),
            (("tree", ("leaf", low), high), ("tree", ("leaf", high), low)),
            (shared, shared),
        ]
        facts = [("keep", right, left) if next_int(2) else ("keep", left, right) for left, right in pairs]
        facts.insert(next_int(7), ("skip", atom, atom))
        return Terms(tuple(facts))

    if family == "roundtrip":
        word = f"Name {next_int(1000)}"
        unicode_atom = ("é", "e\u0301", "λ", "漢")[next_int(4)] + "🪐"
        escape = ((r"'a\nb'", "a\nb"), (r"'a\\b'", "a\\b"), (r"'a\tb'", "a\tb"))[next_int(3)]
        a, b, c = ("ABC", "ABA", "ABB", "AAB", "AAA")[seed % 5]
        shared = ("node", a, ("pair", b, a), c)
        minus, times = '"-"', '"*"'
        precedence = (("a - b * c", (minus, "a", (times, "b", "c"))),
                      ("(a - b) * c", (times, (minus, "a", "b"), "c")))[next_int(2)]
        association = (("a - b - c", (minus, (minus, "a", "b"), "c")),
                       ("a - (b - c)", (minus, "a", (minus, "b", "c"))))[next_int(2)]
        facts = [
            (f"'{word}''s'", word + "'s", False), (f"'{unicode_atom}'", unicode_atom, True),
            (*escape, False), (*precedence, bool(seed % 2)), (*association, not seed % 2),
            (term_text(shared), shared, bool(next_int(2))),
        ]
        facts.insert(next_int(7), ("unused", None, False))
        return RoundTrip(tuple(facts))

    if family == "syntax":
        name = f"item{next_int(1000)}"

        def layout():
            return ("\n" * next_int(3)) + (" " * next_int(5))

        def terminated(kind, before, token, after, code="DPL0003"):
            marker = f"next_{kind}_{next_int(1000)}"
            gap = (" ", "\n", " /* . */ ", " % ignored.\n")[next_int(4)]
            suffix = f"{after}.{gap}{marker}.\n"
            return Malformed(kind, layout() + before, token, suffix, code, marker)

        facts = [
            terminated("argument", name + "(a " + layout(), "b", ")"),
            terminated("tail", name + "([a|" + layout(), "]", ")"),
            terminated("priority", "X = " + layout(), r"\+", " ;(a,b)", "DPL0004"),
            terminated("adjacent", name + " " + layout(), "extra", "", "DPL0005"),
            Malformed("missing", layout() + name + "(a)", "", "", "DPL0005"),
            Malformed("quote", layout(), "'" + name, "", "DPL0002"),
        ]
        facts.insert(next_int(7), Malformed("skip", "unused.", "", "", ""))
        return Syntax(tuple(facts))

    if family == "exceptions":
        kinds = ["inner", "bypass", "relay", "failed", "closed", "cut"]
        facts = [(kind, f"v{next_int(1000)}", bool(next_int(2))) for kind in kinds]
        for i in range(len(facts) - 1, 0, -1):
            j = next_int(i + 1)
            facts[i], facts[j] = facts[j], facts[i]
        if seed & 4:
            facts.append(("escape", f"v{next_int(1000)}", bool(next_int(2))))
        else:
            facts.append(next(fact for fact in facts if fact[0] == "inner"))
        return Exceptions(tuple(facts), cut_goal=bool(seed & 1), cut_handler=bool(seed & 2))

    if family == "streams":
        facts = []
        for action in ("error", "eof_code", "reset"):
            # Exercise both code and character operations on supplementary characters.
            a, b = 0x1F300 + next_int(256), (0xE9, 0x3BB, 0x6F22, 0x301)[next_int(4)]
            if next_int(2):
                a, b = b, a
            facts.append(("text", action, a, b, 97 + next_int(26), 0x1F600 + next_int(64)))
            facts.append(("binary", action, 245 + next_int(11), 0, 1 + next_int(244), next_int(256)))
        for i in range(len(facts) - 1, 0, -1):
            j = next_int(i + 1)
            facts[i], facts[j] = facts[j], facts[i]
        facts.insert(1 + next_int(6), ("closed", "error", 0, 0, 0, 0))
        return Streams(tuple(facts))

    if family == "positions":
        facts = []
        for slot in ("start", "middle", "last"):
            wide = 0x1F300 + next_int(256)
            narrow = (0xE9, 0x3BB, 0x6F22, 0x301)[next_int(4)]
            a, b = (wide, narrow) if next_int(2) else (narrow, wide)
            facts.append(("text", slot, a, b, 97 + next_int(26), b + 1))
            a, d = (0, 255) if next_int(2) else (255, 0)
            facts.append(("binary", slot, a, 128 + next_int(127), 1 + next_int(127), d))
        for i in range(len(facts) - 1, 0, -1):
            j = next_int(i + 1)
            facts[i], facts[j] = facts[j], facts[i]
        facts.insert(next_int(7), ("fixed", "start", 0, 0, 0, 0))
        return Positions(tuple(facts))

    if family == "redirection":
        facts = []
        for route in ("direct", "redo", "caught"):
            a, b = 0x1F300 + next_int(256), (0xE9, 0x3BB, 0x6F22, 0x301)[next_int(4)]
            if next_int(2):
                a, b = b, a
            facts.append(("text", route, a, b, 97 + next_int(26), 65 + next_int(26)))
            a, b = (0, 255) if next_int(2) else (255, 0)
            facts.append(("binary", route, a, b, 1 + next_int(254), 65 + next_int(26)))
        for i in range(len(facts) - 1, 0, -1):
            j = next_int(i + 1)
            facts[i], facts[j] = facts[j], facts[i]
        facts.insert(1 + next_int(6), ("closed", "direct", 0, 0, 0, 0))
        return Redirection(tuple(facts))

    if family == "fileterms":
        facts = []
        patterns = ["AAB", "ABA", "ABB", "BAA", "BAB", "BBA"]
        for kind, layout in product(("argument", "tail", "priority"), ("inline", "lines")):
            # The full stop inside the quoted atom and the ones in comments are not terminators.
            letter = ("é", "e\u0301", "λ", "漢")[next_int(4)]
            label = letter + ". " + chr(0x1F300 + next_int(256))
            facts.append(FileTerm(kind, layout, label, patterns.pop(next_int(len(patterns)))))
        facts.insert(next_int(7), FileTerm("invalid", "", "", ""))
        return FileTerms(tuple(facts))

    if family == "operators":
        name, other = f"join{next_int(1000)}", f"link{next_int(1000)}"
        unary = ["fx", "fy", "xf", "yf", "fx", "yf"]
        facts = []
        for initial, changed in product(("yfx", "xfy", "xfx"), repeat=2):
            if initial == changed:
                continue
            p, q = 1 + next_int(499), 500 + next_int(500)
            if next_int(2):
                p, q = q, p
            facts.append(OperatorCase(name, other, p, q, initial, changed, unary.pop(next_int(len(unary)))))
        facts.insert(next_int(7), OperatorCase(name, other, 350, 0, "invalid", "none", "none"))
        return Operators(tuple(facts))

    if family == "readerflags":
        facts = []
        escapes = [(r"\n", 10), (r"\t", 9), (r"\\", 92), (r'\"', 34), ("\\101\\", 65), ("\\x3BB\\", 955)]
        for initial, changed in product(("chars", "codes", "atom"), repeat=2):
            if initial == changed:
                continue
            source = "jqvz"[next_int(4)]  # Never rewrite the row functor.
            target, replacement = "abc"[next_int(3)], "fgh"[next_int(3)]
            escape, value = escapes.pop(next_int(len(escapes)))
            facts.append(ReaderCase(initial, changed, source, target, replacement, escape, value,
                                    0x1F300 + next_int(256)))
        facts.insert(next_int(7), ReaderCase("invalid", "none", "j", "a", "f", "", 0, 0))
        return ReaderFlags(tuple(facts))

    if family == "atoms":
        astral = 0x1F300 + next_int(256)
        letter = 97 + next_int(26)
        pair = (astral, letter)
        bad = (-1, 0xD800, 0xDFFF, 0x110000)[next_int(4)]
        facts = [
            AtomCase("empty", ()),
            AtomCase("overlap", (astral,) * 3, (astral,) * 2),
            AtomCase("twice", pair * 2, pair),
            AtomCase("accent", (101, 0x301, astral), (0x301,)),
            AtomCase("edges", (0, 0xD7FF, 0xE000, 0x10FFFF)),
            AtomCase("absent", pair, (letter, astral)),
            AtomCase("invalid", (letter, bad)),
        ]
        for i in range(len(facts) - 1, 0, -1):
            j = next_int(i + 1)
            facts[i], facts[j] = facts[j], facts[i]
        return Atoms(tuple(facts))

    if family != "walk":
        raise ValueError(f"Unknown property family {family!r}")

    def node():
        return "abcd"[next_int(4)]

    start = node()
    steps = 2 + next_int(2)
    edges = [(node(), node(), next_int(11) - 5) for _ in range(4 + next_int(3))]
    # Some starts have no continuation. Others deliberately include a loop and repeated facts.
    if seed % 5:
        edges[0] = (start, start, edges[0][2])
    edges.append(edges[next_int(len(edges))])
    return Walk(start, steps, tuple(edges), ("all", "cycle", "first", "no_return")[seed % 4])


def from_case(case):
    family, seed = identity(case)
    return generate(seed, family)


def fixtures(rows):
    cases = dict.fromkeys(case for case, _, _ in rows if case.startswith("property#"))
    if len({identity(case)[1] for case in cases}) > MAX_COUNT:
        raise ValueError("Invalid property selection")
    for case in cases:
        name = case.split("#")[1]
        program = from_case(case)
        yield case, name, program.source(name), list(program.events())
