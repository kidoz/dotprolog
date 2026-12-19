:- module(checkout, [quote/3]).
:- use_module(inventory, [available/2]).

quote(Item, Quantity, Quote) :-
    Quantity > 0,
    available(Item, Units),
    Quantity =< Units,
    discount_percent(Quantity, Percent),
    calculate_price(Item, Quantity, Percent, Quote).

discount_percent(Quantity, 10) :- Quantity >= 5, !.
discount_percent(_, 0).
