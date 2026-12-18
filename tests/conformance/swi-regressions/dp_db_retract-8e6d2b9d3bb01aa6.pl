% seed 2 StrictIso-vm
% SWI-Prolog dp_db_retract removed(start,[-2,4,-2,3,3,-4,-2,back(-2)]) removed(-2,[4,-2,3,3,-4,-2,back(-2)]) removed(4,[-2,3,3,-4,-2,back(-2)]) removed(-2,[3,3,-4,-2,back(-2)]) removed(3,[3,-4,-2,back(-2)]) removed(3,[-4,-2,back(-2)]) removed(-4,[-2,back(-2)]) removed(-2,[back(-2)])
:- dynamic(dp_store_retract/1).
dp_store_retract(start).
dp_store_retract(-2).
dp_store_retract(4).
dp_store_retract(-2).
dp_store_retract(3).
dp_store_retract(3).
dp_store_retract(-4).
dp_store_retract(-2).
dp_db_retract(X) :- retract(dp_store_retract(V)), (V == start -> assertz(dp_store_retract(back(-2))) ; true), findall(N,dp_store_retract(N),L), X = removed(V,L).
