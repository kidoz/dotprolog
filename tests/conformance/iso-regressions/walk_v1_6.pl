% property#walk_v1_6 Modern matrix
% group 7.8.4 !
% expect X=path(d,d,d,d) Y=3
% expect X=path(d,d,d,d) Y=3
% expect X=path(d,d,d,d) Y=3
% expect X=path(d,d,d,d) Y=3
% expect end
:- dynamic(journal/1).
edge_walk_v1_6(d, d, 1).
edge_walk_v1_6(d, d, 1).
walk_v1_6(X, Y) :-
    edge_walk_v1_6(d, N1, W1),
    !,
    edge_walk_v1_6(N1, N2, W2),
    edge_walk_v1_6(N2, N3, W3),
    X = path(d, N1, N2, N3),
    Y is W1 + W2 + W3.
