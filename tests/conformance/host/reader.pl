before(xray).
:- include('settings.pl').
after(xray joins left joins "ab").

reader_directives :-
    before(A), after(B), A == 'xray', B == joins(zray,joins(left,[97,98])).
% trailing layout
