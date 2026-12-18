% seed 2 StrictIso-vm
% SWI-Prolog dp_raise before(-4) !problem(-4,[A,A])
dp_raise(X) :- (X = before(-4) ; throw(problem(-4,[V,V]))).
