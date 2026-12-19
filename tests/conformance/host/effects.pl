% Observable effects are checked by the embedding host after each compiled call.
halt_zero :- write(before), (halt, write(after) ; write(fallback)).
halt_status :- write(before), (halt(37), write(after) ; write(fallback)).

flush_default :- flush_output.
flush_named :- flush_output(user_output).
flush_error(Goal) :- catch((call(Goal), fail), error(system_error,_), true).

text_position(Path) :-
    current_input(Old),
    open(Path, read, S, [alias(probe),reposition(true)]),
    stream_property(S, alias(probe)), set_input(S),
    \+ at_end_of_stream, \+ at_end_of_stream(probe),
    read(First), First == first, stream_property(S, position(P)),
    read(probe,Second), Second == second, read(S,End), End == end_of_file,
    at_end_of_stream, at_end_of_stream(S),
    set_stream_position(probe,P), \+ at_end_of_stream,
    read(Again), Again == second, set_input(Old), close(S).

binary_bytes(Path) :-
    open(Path, write, S, [type(binary)]),
    current_output(Old), set_output(S), put_byte(0), put_byte(S,255),
    put_byte(84), put_byte(S,116), flush_output, set_output(Old), close(S).

read_variables :-
    read_term(T,[variables(V),variable_names(N),singletons(S)]),
    T = f(B,A,C,B2,Anon,D,A2), B == B2, A == A2,
    V == [B,A,C,Anon,D], N == ['B'=B,'A'=A,'_C'=C,'_D'=D],
    S == ['_C'=C,'_D'=D], sort(V,Distinct), Distinct = [_,_,_,_,_].

write_variables :-
    put_char('['), write_term(f(X,X),[variable_names(['A'=X,'B'=X])]),
    put_code(44), write_term('$VAR'(27),[numbervars(true)]), put_char(']'), nl,
    write_canonical('$VAR'(27)), nl(user_output), write_canonical([1,2,3]).

syntax_error :- catch((read(_), fail), error(syntax_error(_),_), true).
call_conversion :-
    G = (write(3),3), catch((call(G), fail), error(type_error(callable,C),_), true), C == G.
memory_limit :-
    catch((functor(A,f,255), functor(B,g,255), A = B, fail), error(resource_error(memory),_), true),
    var(A), var(B).
after_limit :- functor(T,f,2), T = f(a,b).
