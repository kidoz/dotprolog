% seed 2 StrictIso-il
% SWI-Prolog dp_branch 3 -2
dp_value(3).
dp_value(3).
dp_branch(X) :- (dp_value(Y) -> (X = Y ; X = -2)).
