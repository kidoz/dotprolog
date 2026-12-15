% Part 1 6.4.2.1. Check the character after a control letter in compiled source.
reader_escapes :-
    atom_codes('\n\'', [10,39]),
    atom_codes('\t\\', [9,92]),
    atom_codes('\r\x41\', [13,65]),
    atom_codes('\a\101\', [7,65]),
    0'\v =:= 11.
