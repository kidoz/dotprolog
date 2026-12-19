% Each lookup must yield precisely the expected declarations for this mode.
identity_conversion :-
    current_prolog_flag(char_conversion,on), \+ current_char_conversion(_,_).

initial_operators(Mode) :-
    prefix_names(Mode, [dynamic,discontiguous,multifile,ensure_loaded,include,
                        initialization,module,use_module,meta_predicate]),
    initial_op(Mode,'*->',1050,xfy), initial_op(Mode,':=',990,xfx),
    initial_op(Mode,'xor',500,yfx), initial_op(Mode,'rdiv',400,yfx),
    initial_op(Mode,'.',100,yfx), initial_op(Mode,'$',1,fx).
prefix_names(_, []).
prefix_names(Mode, [Name|Names]) :-
    initial_op(Mode,Name,1150,fx), prefix_names(Mode,Names).
initial_op(strict,Name,_,_) :- findall(P-S,current_op(P,S,Name),[]).
initial_op(modern,Name,Priority,Spec) :-
    findall(P-S,current_op(P,S,Name),Ops), Ops == [Priority-Spec].

operator_conflicts :-
    catch((op(200,xf,+), fail), error(permission_error(create,operator,+),_), true),
    current_op(500,yfx,+), current_op(200,fy,+), \+ current_op(_,xf,+),
    catch((op(700,xfx,','), fail), error(permission_error(modify,operator,','),_), true),
    current_op(1000,xfy,',').

write_spacing(strict) :-
    catch((write_term(f(a,[b,c]),[spacing(next_argument)]),fail),
          error(domain_error(write_option,spacing(next_argument)),_),true).
write_spacing(modern) :- write_term(f(a,[b,c]),[spacing(next_argument)]).

occurs_check(strict) :-
    catch((current_prolog_flag(occurs_check,_),fail),error(domain_error(prolog_flag,occurs_check),_),true),
    catch((set_prolog_flag(occurs_check,true),fail),error(domain_error(prolog_flag,occurs_check),_),true),
    \+ (current_prolog_flag(F,_), F == occurs_check).
occurs_check(modern) :-
    current_prolog_flag(occurs_check,false), set_prolog_flag(occurs_check,true),
    current_prolog_flag(occurs_check,true), \+ (X = f(X)), var(X).

extension_output(strict) :-
    catch((direct,fail), error(existence_error(procedure,writeln/1),_), true),
    catch((meta,fail), error(existence_error(procedure,writeln/1),_), true).
extension_output(modern) :- direct, meta.
direct :- writeln(direct).
meta :- G = writeln(meta), call(G).
