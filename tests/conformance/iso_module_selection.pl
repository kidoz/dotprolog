% Filter one public library name, then propagate the result through a full reexport.
:- module(measures).
:- export([length/2, reverse/2]).
:- end_module(measures).
:- module(short_list).
:- reexport(measures, [length/2]).
:- end_module(short_list).
:- module(public_list).
:- reexport(short_list).
:- end_module(public_list).
:- module(selection_client).
:- export(verify/0).
:- end_module(selection_client).

:- body(measures).
length([], none).
length([_|Rest], more(N)) :- length(Rest, N).
reverse([A,B], pair(B,A)).
:- end_body(measures).

:- body(selection_client).
:- import(public_list).
reverse([A,B], local(A,B)).
verify :-
    findall(N, length([a,b], N), [more(more(none))]),
    findall(R, call(reverse([a,b], R)), [local(a,b)]),
    measures:reverse([a,b], pair(b,a)),
    predicate_property(length(_,_), imported_from(public_list)),
    predicate_property(length(_,_), defined_in(measures)),
    predicate_property(public_list:length(_,_), exported),
    \+ predicate_property(public_list:reverse(_,_), exported),
    predicate_property(reverse(_,_), defined_in(selection_client)).
:- end_body(selection_client).
