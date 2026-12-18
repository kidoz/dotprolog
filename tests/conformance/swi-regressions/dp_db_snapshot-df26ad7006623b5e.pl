% seed 2 StrictIso-vm
% SWI-Prolog dp_db_snapshot seen(start,[front(3),start,-2,-2,3,3,-4,-2,back(-2)]) seen(-2,[front(3),start,-2,-2,3,3,-4,-2,back(-2)]) seen(4,[front(3),start,-2,-2,3,3,-4,-2,back(-2)]) seen(-2,[front(3),start,-2,-2,3,3,-4,-2,back(-2)]) seen(3,[front(3),start,-2,-2,3,3,-4,-2,back(-2)]) seen(3,[front(3),start,-2,-2,3,3,-4,-2,back(-2)]) seen(-4,[front(3),start,-2,-2,3,3,-4,-2,back(-2)]) seen(-2,[front(3),start,-2,-2,3,3,-4,-2,back(-2)])
:- dynamic(dp_store_snapshot/1).
dp_store_snapshot(start).
dp_store_snapshot(-2).
dp_store_snapshot(4).
dp_store_snapshot(-2).
dp_store_snapshot(3).
dp_store_snapshot(3).
dp_store_snapshot(-4).
dp_store_snapshot(-2).
dp_db_snapshot(X) :- dp_store_snapshot(V), (V == start -> once(retract(dp_store_snapshot(4))), asserta(dp_store_snapshot(front(3))), assertz(dp_store_snapshot(back(-2))) ; true), findall(N,dp_store_snapshot(N),L), X = seen(V,L).
