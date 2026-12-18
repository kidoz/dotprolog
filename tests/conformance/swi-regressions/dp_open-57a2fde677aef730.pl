% seed 2 StrictIso-vm
% SWI-Prolog dp_open bundle([-2,A,3|B],B,A) bundle([4,A,3|B],B,A) bundle([-2,A,3|B],B,A) bundle([3,A,3|B],B,A) bundle([3,A,3|B],B,A) bundle([-4,A,3|B],B,A) bundle([-2,A,3|B],B,A)
dp_value(-2).
dp_value(4).
dp_value(-2).
dp_value(3).
dp_value(3).
dp_value(-4).
dp_value(-2).
dp_open(X) :- dp_value(N), X = bundle([N,A,3|T], T, A).
