% The separator, the quoted atom and the character code have distinct roles.
bar([left,'|'|right], 0'|).

verify :-
    bar(Term, Code),
    Term == '.'(left, '.'('|', right)), Code == 124,
    findall(X, last_clause(X), Values), Values == [kept].

last_clause(kept). /* last_clause(discarded). */
% last_clause(unfinished
