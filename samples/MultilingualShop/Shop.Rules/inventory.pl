:- module(inventory, [available/2]).

available(Item, Units) :-
    available_units(Item, Units).
