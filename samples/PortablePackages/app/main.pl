:- use_module(library(portable_greeting), [greet/1]).
:- initialization(main).

main :- greet(Word), writeln(Word).
