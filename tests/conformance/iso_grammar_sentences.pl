% Part 3, 8.18.1.4–5. The host checks both generators to exhaustion.
:- module(sentences).
:- export([verify/1, generate/1, generate_full/1]).
:- end_module(sentences).
:- body(sentences).
article --> [the] | [a].
subject_word --> [boy] | [girl].
action --> [likes] | [scares].
subject --> article, subject_word.
subject --> subject_word.
predicate_words --> action.
predicate_words --> action, subject.
sentence --> subject, predicate_words.

generate(Words) :- phrase(sentence, Words).
generate_full(Words) :- phrase(sentence, Words, []).

verify(_) :-
    phrase([the], [the]),
    phrase(sentence, [the,girl,likes,the,boy]),
    \+ phrase(sentence, [the,girl,likes,the,boy,today]),
    phrase(sentence, [the,girl,likes]),
    findall(Rest, phrase(subject, [the,girl,scares,the,boy], Rest), [[scares,the,boy]]),
    findall(Tail, phrase(sentence, [the,girl,likes,the,boy,today], Tail),
            [[the,boy,today],[today]]),
    \+ generate_full([the,girl,likes,the,boy,today]).
:- end_body(sentences).
