before(qray).
:- include('lib/reader.pl').
after(qray joins "ab").

verify :-
    before('qray'),
    after(Term), Term == joins(zray,ab),
    current_op(650, xfy, 'joins').
