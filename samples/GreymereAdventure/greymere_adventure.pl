% The Ember Crown of Greymere
% An original, old-school fantasy text adventure for DotProlog.

:- module(greymere_adventure, [main/0]).

:- use_module(greymere_art).

:- dynamic here/1.
:- dynamic player_hp/1.
:- dynamic holding/1.
:- dynamic at/2.
:- dynamic alive/1.
:- dynamic enemy_hp/2.
:- dynamic flag/1.
:- dynamic visited/1.
:- dynamic enemy_ready/1.

:- initialization(main).

% ---------------------------------------------------------------------------
% Starting state
% ---------------------------------------------------------------------------

here(village_square).
visited(village_square).
player_hp(14).
holding(hunter_knife).

at(sun_medallion, ruined_chapel).
at(healing_draught, flooded_vault).
at(steel_sword, old_armory).
at(iron_shield, old_armory).
at(lantern, gatehouse).
at(rope, gatehouse).
at(moonleaf, herb_garden).
at(spring_water, well_house).
at(watch_oath, archive).
at(rune_codex, scriptorium).
at(ember_dust, sunken_crypt).

alive(mire_goblin).
alive(oathless_knight).
alive(bone_warden).
alive(morvane).

enemy_hp(mire_goblin, 4).
enemy_hp(oathless_knight, 6).
enemy_hp(bone_warden, 10).
enemy_hp(morvane, 14).

% ---------------------------------------------------------------------------
% Story world
% ---------------------------------------------------------------------------

room_title(village_square, 'Greymere Village Square').
room_title(old_road, 'The Old North Road').
room_title(keep_gate, 'Gate of Gloamwatch Keep').
room_title(outer_courtyard, 'The Outer Courtyard').
room_title(gatehouse, 'The Fallen Gatehouse').
room_title(great_hall, 'The Great Hall').
room_title(ruined_chapel, 'Chapel of the First Sun').
room_title(old_armory, 'The Old Armory').
room_title(crypt_stair, 'The Lightless Stair').
room_title(ossuary, 'The Ossuary').
room_title(flooded_vault, 'The Flooded Vault').
room_title(inner_sanctum, 'The Ember Sanctum').
room_title(herb_garden, 'The Moonleaf Garden').
room_title(well_house, 'The Old Well House').
room_title(prison, 'The Forgotten Prison').
room_title(archive, 'The Keep Archive').
room_title(bell_tower, 'The Three Bells').
room_title(scriptorium, 'The Star Scriptorium').
room_title(observatory, 'The Starless Observatory').
room_title(sunken_crypt, 'The Sunken Crypt').

room_description(village_square,
    'Rain needles the roofs of Greymere. The villagers have barred their doors, and Reeve Elowen waits beneath the dead ash tree.').
room_description(old_road,
    'The north road climbs through black pines. Wolf tracks vanish beneath a fall of soot that no hearth made.').
room_description(keep_gate,
    'Gloamwatch Keep crowns the ridge. A gate of green-black iron stands between you and its abandoned court.').
room_description(outer_courtyard,
    'Broken gargoyles stare into a weed-choked court. The keep doors yawn north; a fallen gatehouse leans to the east.').
room_description(gatehouse,
    'Splintered bunks and rusted spearheads litter the gatehouse. A heap of stolen blankets lies in one corner.').
room_description(great_hall,
    'Tattered banners hang above a long stone table. The chapel lies east, the armory west, the archive north, and cold air rises from stairs below.').
room_description(ruined_chapel,
    'Dawn is painted on the cracked apse above the altar, though no sunlight reaches it.').
room_description(old_armory,
    'The crest of the watch is carved into the wall. Beneath it, weapon racks sag under centuries of dust.').
room_description(crypt_stair,
    'Your lantern reveals steps carved through the roots of the hill. Old names cover the walls, each scratched out except one: Morvane.').
room_description(ossuary,
    'Skulls fill alcoves from floor to ceiling. A door of red stone waits to the north, and dark water glimmers to the east.').
room_description(flooded_vault,
    'Knee-deep water laps at an open coffer. A mosaic stair descends into a sunless crypt.').
room_description(inner_sanctum,
    'Embers orbit a basalt throne.').

room_description(herb_garden,
    'Pale moonleaf grows behind a broken wall. Herbalist Mara in the village knows its healing properties.').
room_description(well_house,
    'A stone basin catches the clear spring. Beside it, a broken ladder descends into a prison.').
room_description(prison,
    'A narrow cell lies beneath the well. A torn blanket and tally marks tell of a long captivity.').
room_description(archive,
    'Above the lectern a mural shows the bell ritual: birth at DAWN, death at DUSK, rebirth at NOON. Stairs climb to the bells; a scriptorium lies east.').
room_description(bell_tower,
    'Three bells hang above the valley: dawn, noon, and dusk. Ring them in the order of the life painted in the archive to break the sun seal.').
room_description(scriptorium,
    'Copper star charts cover the walls. Ashes glitter between the floor tiles. A narrow stair climbs to the observatory.').
room_description(observatory,
    'A great brass telescope points through the open roof at the red star. The ghost of Astronomer Lyra studies the heavens.').
room_description(sunken_crypt,
    'Broken funerary masks gleam under the water beside a collapsed stone hand.').

% Each passage is stated once. exit/3 reasons out the reverse direction.
passage(village_square, north, old_road).
passage(old_road, north, keep_gate).
passage(keep_gate, north, outer_courtyard).
passage(outer_courtyard, north, great_hall).
passage(outer_courtyard, east, gatehouse).
passage(great_hall, east, ruined_chapel).
passage(great_hall, west, old_armory).
passage(great_hall, down, crypt_stair).
passage(crypt_stair, down, ossuary).
passage(ossuary, east, flooded_vault).
passage(ossuary, north, inner_sanctum).
passage(old_road, east, herb_garden).
passage(outer_courtyard, west, well_house).
passage(well_house, down, prison).
passage(great_hall, north, archive).
passage(archive, up, bell_tower).
passage(archive, east, scriptorium).
passage(scriptorium, up, observatory).
passage(flooded_vault, down, sunken_crypt).

opposite(north, south).
opposite(south, north).
opposite(east, west).
opposite(west, east).
opposite(up, down).
opposite(down, up).

exit(From, Direction, To) :-
    passage(From, Direction, To).
exit(From, Direction, To) :-
    passage(To, Opposite, From),
    opposite(Direction, Opposite).

% ---------------------------------------------------------------------------
% Names, lore, and creatures
% ---------------------------------------------------------------------------

item_name(hunter_knife, 'hunter''s knife').
item_name(keep_key, 'Gloamwatch keep key').
item_name(lantern, 'brass lantern').
item_name(sun_medallion, 'sun medallion').
item_name(steel_sword, 'Gloamwatch steel sword').
item_name(iron_shield, 'iron shield').
item_name(healing_draught, 'healing draught').
item_name(bone_key, 'bone key').
item_name(ember_crown, 'Ember Crown').
item_name(rope, 'coil of rope').
item_name(moonleaf, 'moonleaf sprig').
item_name(spring_water, 'bottle of spring water').
item_name(herbal_tonic, 'moonleaf tonic').
item_name(watch_oath, 'oath of the watch').
item_name(ash_ward, 'bellkeeper''s ash ward').
item_name(rune_codex, 'astronomer''s rune codex').
item_name(ember_dust, 'pinch of ember dust').
item_name(star_lens, 'lens of the red star').
item_name(dawn_prism, 'dawn prism').
item_name(ember_draught, 'ember draught').

item_description(rope,
    'A sturdy coil. Use it at the well house to replace the broken ladder.').
item_description(moonleaf,
    'A medicinal herb. Mara can teach you to brew it with spring water.').
item_description(spring_water,
    'Clean water sealed in a bottle, suitable for a herbal tonic or ember draught.').
item_description(herbal_tonic,
    'A single dose that restores eight health, up to fourteen.').
item_description(watch_oath,
    'Stand between the dark and the door. Use this oath before the oathless knight to remind him whom he served.').
item_description(ash_ward,
    'Tomas made this charm against Morvane. Carrying it reduces every blow from the wraith by two.').
item_description(rune_codex,
    'Lyra''s grammar maps runes to plain words. Try translate([star,crown,wolf]). Those three signs also open the observatory lens mount.').
item_description(ember_dust,
    'Warm ash gathered from a fallen star. Lyra knows how to brew it with spring water.').
item_description(star_lens,
    'A crystal lens cut into three facets. It belongs in the observatory telescope.').
item_description(dawn_prism,
    'A captive sunrise in crystal. It adds 3 damage against Morvane and reduces his blows by 1.').
item_description(ember_draught,
    'A golden restorative brewed from ember dust and spring water. It restores ten health, up to fourteen.').

item_description(hunter_knife,
    'A practical blade. It has dressed more rabbits than monsters, but the edge is honest.').
item_description(keep_key,
    'A long iron key bearing the worn wolf sigil of Gloamwatch Keep.').
item_description(lantern,
    'Blue witchlight burns inside this old brass lantern without oil or heat.').
item_description(sun_medallion,
    'The medallion is warm. Its rays were engraved to turn restless dead and pierce their shadow-magic.').
item_description(steel_sword,
    'The balanced arming sword still bears the words: Stand between the dark and the door.').
item_description(iron_shield,
    'A heavy round shield. The painted white wolf has nearly faded away.').
item_description(healing_draught,
    'A ruby liquid in a crystal flask. One swallow should restore six health, up to the maximum of fourteen.').
item_description(bone_key,
    'Seven finger bones have been bound into the shape of a key. It is unpleasantly cold.').
item_description(ember_crown,
    'Greymere''s lost crown is black iron set with a living coal. In worthy hands, its fire protects rather than consumes.').

enemy_name(mire_goblin, 'mire goblin').
enemy_name(oathless_knight, 'oathless knight').
enemy_name(bone_warden, 'bone warden').
enemy_name(morvane, 'Lord Morvane, the Cinder Wraith').

enemy_location(mire_goblin, gatehouse).
enemy_location(oathless_knight, old_armory).
enemy_location(bone_warden, ossuary).
enemy_location(morvane, inner_sanctum).

enemy_damage(mire_goblin, 2).
enemy_damage(oathless_knight, 2).
enemy_damage(bone_warden, 3).
enemy_damage(morvane, 4).

undead(oathless_knight).
undead(bone_warden).
undead(morvane).

defeat_words(mire_goblin,
    'The goblin drops its notched cleaver and escapes through a gap too small for you to follow.').
defeat_words(oathless_knight,
    'The empty armor falls apart. A whisper escapes its helm: My watch is ended.').
defeat_words(bone_warden,
    'The warden collapses into lifeless bones. A crooked key clatters among them.').
defeat_words(morvane,
    'Sun-fire tears through Morvane''s shadow. With a cry like a dying furnace, the wraith is gone. The Ember Crown falls upon the throne.').

drop_on_defeat(bone_warden, bone_key).
drop_on_defeat(morvane, ember_crown).

% ---------------------------------------------------------------------------
% Presentation
% ---------------------------------------------------------------------------

banner :-
    nl,
    writeln('============================================================'),
    writeln('              THE EMBER CROWN OF GREYMERE'),
    writeln('============================================================'),
    writeln('An old-school fantasy adventure written entirely in Prolog.'),
    nl,
    writeln('For three nights, a red star has burned above ruined Gloamwatch'),
    writeln('Keep. Now the dead walk and winter grain turns to ash. Reeve'),
    writeln('Elowen believes the traitor-lord Morvane has awakened below'),
    writeln('the keep and stolen the Ember Crown that once guarded Greymere.'),
    nl,
    writeln('Type help. for commands. Every command ends with a period.'),
    writeln('Type graphics(on). for ANSI art, or graphics(ascii). for uncolored art.'),
    nl.

look :-
    here(Room),
    room_title(Room, Title),
    nl,
    styled(title, '--- ~w ---~n', [Title]),
    room_artwork(Room),
    room_description(Room, Description),
    writeln(Description),
    show_landmarks(Room),
    show_enemy(Room),
    show_items(Room),
    show_exits(Room),
    show_health.

room_artwork(scriptorium) :-
    \+ at(rune_codex, scriptorium),
    !,
    artwork(empty_lectern).
room_artwork(Room) :-
    artwork(Room).

show_enemy(Room) :-
    (   enemy_here(Room, Enemy)
    ->  enemy_name(Enemy, Name),
        enemy_hp(Enemy, Health),
        artwork(Enemy),
        styled(danger, 'DANGER: ~w is here (health ~d).~n', [Name, Health])
    ;   true
    ).

show_items(Room) :-
    forall(
        at(Item, Room),
        (item_name(Item, Name), styled(ember, 'You see the ~w here.~n', [Name]))
    ).

show_exits(Room) :-
    styled(title, 'Exits:', []),
    forall(exit(Room, Direction, _), format(' ~w', [Direction])),
    nl.

help :-
    nl,
    writeln('Commands (remember the final period):'),
    writeln('  look.                 describe your location'),
    writeln('  go(north).            travel north, south, east, west, up, or down'),
    writeln('  route_to(archive).    find a path through places you have visited'),
    writeln('  search.               search once for concealed objects and clues'),
    writeln('  talk(reeve).          speak to someone nearby'),
    writeln('  take(lantern).        pick up a visible item'),
    writeln('  drop(lantern).        put down a carried item'),
    writeln('  examine(lantern).     inspect a visible or carried item'),
    writeln('  attack.               fight the creature in your location'),
    writeln('  guard.                brace against the next enemy attack'),
    writeln('  ring(dawn).           ring dawn, noon, or dusk in the bell tower'),
    writeln('  translate([star]).    decode runes while carrying the codex'),
    writeln('  attune([star,crown,wolf]). align the observatory telescope'),
    writeln('  brew(herbal_tonic).   combine ingredients after learning a recipe'),
    writeln('  rest.                 recover your health in the village'),
    writeln('  journal.              review your quests and clues'),
    writeln('  map.                  list explored places and their paths'),
    writeln('  use(healing_draught). use a carried item'),
    writeln('  inventory.            list your equipment'),
    writeln('  status.               show health and combat strength'),
    writeln('  graphics(on).         enable ANSI colors and illustrations'),
    writeln('  graphics(ascii).      show illustrations without colors'),
    writeln('  graphics(off).        return to plain text'),
    writeln('  help.                 show these commands'),
    writeln('  quit.                 leave the story').

inventory :-
    nl,
    (   holding(_)
    ->  writeln('You are carrying:'),
        forall(
            holding(Item),
            (item_name(Item, Name), format('  - ~w~n', [Name]))
        )
    ;   writeln('You are carrying nothing.')
    ).

status :-
    player_hp(Health),
    weapon_damage(BaseDamage),
    shield_reduction(Protection),
    format('Health: ~d/14. Weapon damage: ~d. Shield protection: ~d.~n',
        [Health, BaseDamage, Protection]),
    show_health,
    (   holding(sun_medallion)
    ->  writeln('The sun medallion adds 2 damage against undead creatures.')
    ;   true
    ),
    (   holding(ash_ward)
    ->  writeln('The ash ward reduces damage from Morvane by 2 (minimum damage: 1).')
    ;   true
    ),
    (   holding(dawn_prism)
    ->  writeln('The dawn prism adds 3 damage against Morvane and reduces his blows by 1.')
    ;   true
    ),
    (   flag(counter_ready)
    ->  writeln('Your next attack gains 2 counterattack damage. Moving away loses this bonus.')
    ;   true
    ).

show_health :-
    player_hp(Health),
    health_bar(Health, 14).

graphics(Mode) :-
    (   set_graphics(Mode)
    ->  format('Graphics: ~w.~n', [Mode]),
        artwork(gloamwatch),
        look
    ;   writeln('Choose graphics(on)., graphics(ascii)., or graphics(off).')
    ).

% ---------------------------------------------------------------------------
% Movement and barriers
% ---------------------------------------------------------------------------

go(Direction) :-
    here(From),
    (   exit(From, Direction, To)
    ->  enter(From, To)
    ;   format('There is no path ~w from here.~n', [Direction])
    ).

enter(From, To) :-
    (   can_cross(From, To)
    ->  retractall(flag(counter_ready)),
        retract(here(From)),
        assertz(here(To)),
        remember_visit(To),
        look
    ;   true
    ).

can_cross(keep_gate, outer_courtyard) :-
    !,
    (   flag(keep_unlocked)
    ->  true
    ;   holding(keep_key)
    ->  assertz(flag(keep_unlocked)),
        writeln('The reeve''s key groans in the lock. Gloamwatch opens for the first time in sixty years.')
    ;   writeln('The iron gate is locked. Someone in Greymere may still have its key.'),
        fail
    ).
can_cross(great_hall, crypt_stair) :-
    !,
    (   holding(lantern)
    ->  writeln('The lantern''s blue flame pushes the tomb-darkness down the stair.')
    ;   writeln('The stair descends into absolute darkness. You will need a light.'),
        fail
    ).
can_cross(well_house, prison) :-
    !,
    (   flag(rope_secured)
    ->  true
    ;   writeln('The ladder has rotted away. Use a rope here before climbing down.'),
        fail
    ).
can_cross(ossuary, inner_sanctum) :-
    \+ flag(bells_awakened),
    !,
    writeln('A sun seal burns across the red door. The archive and its bells may hold the answer.'),
    fail.
can_cross(ossuary, inner_sanctum) :-
    !,
    (   flag(sanctum_unlocked)
    ->  true
    ;   holding(bone_key)
    ->  assertz(flag(sanctum_unlocked)),
        writeln('The bone key twists like a living hand. The red stone door opens.')
    ;   writeln('The red door has no ordinary lock. The ossuary''s guardian may hold its secret.'),
        fail
    ).
can_cross(flooded_vault, sunken_crypt) :-
    !,
    (   holding(sun_medallion)
    ->  writeln('Sunlight reveals the mosaic stair beneath the water.')
    ;   writeln('The submerged stair is invisible in the dark. A sun-blessed light could reveal it.'),
        fail
    ).
can_cross(_, _).

% ---------------------------------------------------------------------------
% Exploration and conversation
% ---------------------------------------------------------------------------

hidden_at(star_lens, sunken_crypt).

search_lore(scriptorium,
    'Behind a loose chart, Lyra wrote: The red star is a lock. Dawn is its key.').
search_lore(sunken_crypt,
    'The stone hand bears Lyra''s sigil. She hid the lens before Morvane took the keep.').

search :-
    here(Room),
    (   enemy_here(Room, Enemy)
    ->  enemy_name(Enemy, Name),
        format('The ~w will not let you search in peace.~n', [Name])
    ;   flag(searched(Room))
    ->  writeln('You have already searched this place thoroughly.')
    ;   findall(Item, hidden_at(Item, Room), Hidden),
        remember_flag(searched(Room)),
        reveal_hidden(Room, Hidden),
        (   search_lore(Room, Lore)
        ->  writeln(Lore)
        ;   Hidden == []
        ->  writeln('You find nothing concealed here.')
        ;   true
        )
    ).

reveal_hidden(Room, Items) :-
    forall(
        member(Item, Items),
        (   assertz(at(Item, Room)),
            item_name(Item, Name),
            format('Your search reveals the ~w!~n', [Name])
        )
    ).

route_to(Destination) :-
    here(Start),
    (   Start == Destination
    ->  writeln('You are already there.')
    ;   \+ room_title(Destination, _)
    ->  writeln('That place is not recorded in your map.')
    ;   \+ visited(Destination)
    ->  writeln('Explore that place before asking for a route to it.')
    ;   find_route(Start, Destination, [Start], Route)
    ->  room_title(Destination, Title),
        format('Route to ~w:~n', [Title]),
        show_route(Route)
    ;   writeln('No route connects your explored places yet.')
    ).

find_route(Destination, Destination, _, []).
find_route(From, Destination, Seen, [step(Direction, Next)|Route]) :-
    exit(From, Direction, Next),
    visited(Next),
    \+ member(Next, Seen),
    find_route(Next, Destination, [Next|Seen], Route).

show_route(Route) :-
    forall(
        member(step(Direction, Room), Route),
        (room_title(Room, Title), format('  ~w -> ~w~n', [Direction, Title]))
    ).

take(Item) :-
    here(Room),
    (   enemy_here(Room, Enemy)
    ->  enemy_name(Enemy, EnemyName),
        format('The ~w gives you no chance to reach it. You must deal with your foe first.~n',
            [EnemyName])
    ;   at(Item, Room)
    ->  retract(at(Item, Room)),
        assertz(holding(Item)),
        item_name(Item, Name),
        format('You take the ~w.~n', [Name])
    ;   format('You cannot find ~w here.~n', [Item])
    ).

drop(Item) :-
    (   holding(Item),
        Item \== hunter_knife
    ->  retract(holding(Item)),
        here(Room),
        assertz(at(Item, Room)),
        item_name(Item, Name),
        format('You put down the ~w.~n', [Name])
    ;   Item == hunter_knife
    ->  writeln('You keep your last weapon. Greymere is too dangerous for empty hands.')
    ;   format('You are not carrying ~w.~n', [Item])
    ).

examine(Item) :-
    here(Room),
    (   holding(Item)
    ;   at(Item, Room)
    ),
    !,
    item_name(Item, Name),
    item_description(Item, Description),
    format('~w: ~w~n', [Name, Description]).
examine(Item) :-
    format('You see no ~w to examine.~n', [Item]).

talk(reeve) :-
    here(village_square),
    !,
    speak_with_reeve.
talk(herbalist) :-
    here(village_square),
    !,
    remember_flag(tonic_recipe),
    writeln('Mara says, "Bring moonleaf from the garden east of the road and spring water from the keep well. Brew a herbal_tonic with both."').
talk(bellkeeper) :-
    here(prison),
    !,
    rescue_bellkeeper.
talk(astronomer) :-
    here(observatory),
    !,
    speak_with_astronomer.
talk(Person) :-
    format('There is no ~w here to answer you.~n', [Person]).

speak_with_astronomer :-
    flag(prism_attuned),
    flag(ember_recipe),
    !,
    writeln('Lyra smiles. "The telescope is aligned. Even here I can see the first light of dawn."').
speak_with_astronomer :-
    flag(ember_recipe),
    !,
    writeln('Lyra says, "My lens lies below the flooded vault. The medallion will reveal the stair; search the stone hand."'),
    writeln('"Translate the codex, restore the lens, and attune star, crown, wolf. Dawn will answer."').
speak_with_astronomer :-
    remember_flag(ember_recipe),
    writeln('The ghost studies you. "I am Lyra. I hid my star_lens below the flooded vault before Morvane came."'),
    writeln('"My codex turns runes into words. Its three signs align this telescope."'),
    writeln('"I can also teach you ember_draught: brew ember_dust with spring_water to restore ten health."').

speak_with_reeve :-
    holding(ember_crown),
    !,
    ending_victory.
speak_with_reeve :-
    flag(quest_begun),
    !,
    writeln('Elowen says, "Take light, steel, and the sun-blessing. Seek the archive to open the sun seal. Our bellkeeper is missing near the well."').
speak_with_reeve :-
    assertz(flag(quest_begun)),
    assertz(holding(keep_key)),
    writeln('Elowen presses a long iron key into your hand.'),
    writeln('"Morvane betrayed the keep for eternal life. He found only eternal hunger."'),
    writeln('"Bring back the Ember Crown, and dawn may yet return to Greymere."').

% ---------------------------------------------------------------------------
% Combat
% ---------------------------------------------------------------------------

guard :-
    here(Room),
    (   enemy_here(Room, Enemy)
    ->  writeln('You brace for the blow and prepare a counterattack.'),
        remember_flag(guarding),
        enemy_turn(Enemy),
        retractall(flag(guarding)),
        (flag(dead) -> retractall(flag(counter_ready)) ; remember_flag(counter_ready))
    ;   writeln('There is no foe here to guard against.')
    ).

guard_reduction(4) :- flag(guarding), !.
guard_reduction(0).

ward_reduction(morvane, 2) :- holding(ash_ward), !.
ward_reduction(_, 0).

prism_reduction(morvane, 1) :- holding(dawn_prism), !.
prism_reduction(_, 0).

counter_bonus(2) :- retract(flag(counter_ready)), !.
counter_bonus(0).

enemy_here(Room, Enemy) :-
    enemy_location(Enemy, Room),
    alive(Enemy).

weapon_damage(4) :-
    holding(steel_sword),
    !.
weapon_damage(2).

shield_reduction(1) :-
    holding(iron_shield),
    !.
shield_reduction(0).

holy_bonus(Enemy, 2) :-
    undead(Enemy),
    holding(sun_medallion),
    !.
holy_bonus(_, 0).

prism_bonus(morvane, 3) :- holding(dawn_prism), !.
prism_bonus(_, 0).

attack :-
    here(Room),
    (   enemy_here(Room, Enemy)
    ->  player_attack(Room, Enemy)
    ;   writeln('There is nothing here that wishes to fight you.')
    ).

player_attack(Room, Enemy) :-
    weapon_damage(WeaponDamage),
    holy_bonus(Enemy, HolyDamage),
    prism_bonus(Enemy, PrismDamage),
    counter_bonus(CounterDamage),
    Damage is WeaponDamage + HolyDamage + PrismDamage + CounterDamage,
    enemy_hp(Enemy, OldHealth),
    NewHealth is OldHealth - Damage,
    enemy_name(Enemy, Name),
    styled(ember, 'You strike the ~w for ~d damage.~n', [Name, Damage]),
    retract(enemy_hp(Enemy, OldHealth)),
    (   NewHealth =< 0
    ->  assertz(enemy_hp(Enemy, 0)),
        defeat_enemy(Room, Enemy)
    ;   assertz(enemy_hp(Enemy, NewHealth)),
        format('The ~w has ~d health remaining.~n', [Name, NewHealth]),
        enemy_turn(Enemy)
    ).

defeat_enemy(Room, Enemy) :-
    retractall(flag(counter_ready)),
    retract(alive(Enemy)),
    retractall(enemy_ready(Enemy)),
    defeat_words(Enemy, Words),
    writeln(Words),
    forall(
        drop_on_defeat(Enemy, Item),
        (assertz(at(Item, Room)), item_name(Item, Name), format('The ~w lies here.~n', [Name]))
    ).

% Morvane alternates a visible wind-up with a heavy strike. Guarding uses a
% turn, reduces that strike, and readies a single counterattack.
enemy_turn(morvane) :-
    \+ enemy_ready(morvane),
    !,
    assertz(enemy_ready(morvane)),
    writeln('Morvane gathers a storm of cinders. His next blow will be crushing: guard now!').
enemy_turn(Enemy) :-
    (   retract(enemy_ready(Enemy))
    ->  RawDamage = 7
    ;   enemy_damage(Enemy, RawDamage)
    ),
    shield_reduction(Shield),
    ward_reduction(Enemy, Ward),
    prism_reduction(Enemy, Prism),
    guard_reduction(Guard),
    ReducedDamage is RawDamage - Shield - Ward - Prism - Guard,
    (   ReducedDamage < 1
    ->  Damage = 1
    ;   Damage = ReducedDamage
    ),
    player_hp(OldHealth),
    NewHealth is OldHealth - Damage,
    enemy_name(Enemy, Name),
    styled(danger, 'The ~w hits you for ~d damage.~n', [Name, Damage]),
    retract(player_hp(OldHealth)),
    (   NewHealth =< 0
    ->  assertz(player_hp(0)),
        assertz(flag(dead))
    ;   assertz(player_hp(NewHealth)),
        format('You have ~d health remaining.~n', [NewHealth])
    ),
    show_health.

% ---------------------------------------------------------------------------
% Useful items and endings
% ---------------------------------------------------------------------------

drink(Item, Amount) :-
    player_hp(OldHealth),
    (   OldHealth >= 14
    ->  writeln('You are already at full health. Save the medicine for later.')
    ;   RawHealth is OldHealth + Amount,
        (RawHealth > 14 -> NewHealth = 14 ; NewHealth = RawHealth),
        retract(player_hp(OldHealth)),
        assertz(player_hp(NewHealth)),
        retract(holding(Item)),
        styled(life, 'Warmth floods your limbs. Your health rises from ~d to ~d.~n',
            [OldHealth, NewHealth]),
        show_health
    ).

use(rope) :-
    holding(rope),
    here(well_house),
    !,
    retract(holding(rope)),
    remember_flag(rope_secured),
    writeln('You secure the rope to the well beam. The way down is now safe in both directions.').
use(watch_oath) :-
    holding(watch_oath),
    here(old_armory),
    alive(oathless_knight),
    !,
    retractall(flag(counter_ready)),
    retract(alive(oathless_knight)),
    retractall(enemy_hp(oathless_knight, _)),
    assertz(enemy_hp(oathless_knight, 0)),
    remember_flag(knight_redeemed),
    writeln('You speak the watch oath. The knight kneels: "I remember. Take my arms, and keep the door." His spirit passes into the dawn.').
use(Item) :-
    holding(Item),
    recipe(Item, _, Amount, _),
    !,
    drink(Item, Amount).
use(healing_draught) :-
    holding(healing_draught),
    !,
    drink(healing_draught, 6).
use(sun_medallion) :-
    holding(sun_medallion),
    !,
    writeln('The medallion kindles like sunrise. Its power is always active against the undead.').
use(lantern) :-
    holding(lantern),
    !,
    writeln('The lantern''s blue flame reveals old footprints leading toward the crypt stair.').
use(Item) :-
    holding(Item),
    !,
    item_name(Item, Name),
    format('You find no special use for the ~w just now.~n', [Name]).
use(Item) :-
    format('You are not carrying ~w.~n', [Item]).

ending_victory :-
    assertz(flag(victory)),
    nl,
    artwork(victory),
    writeln('Elowen lifts the Ember Crown with both hands. Its coal becomes a'),
    writeln('golden flame, and the red star above Gloamwatch goes dark. Across'),
    writeln('Greymere, hearths awaken and the first clean snow begins to fall.'),
    nl,
    writeln('"You entered the keep as one brave soul," the reeve says.'),
    writeln('"You return as the shield of Greymere."'),
    nl,
    victory_epilogue,
    styled(ember, '                    *** YOU ARE VICTORIOUS ***', []),
    nl.

ending_death :-
    nl,
    artwork(death),
    writeln('Your strength fails, and the dark of Gloamwatch closes over you.'),
    writeln('The red star burns on. Greymere must await another hero.'),
    nl,
    styled(danger, '                         *** THE END ***', []),
    nl.

farewell :-
    nl,
    writeln('You leave the road to Gloamwatch for another day. Farewell.').

% ---------------------------------------------------------------------------
% Quests, crafting, and exploration notes
% ---------------------------------------------------------------------------

remember_flag(Flag) :-
    (flag(Flag) -> true ; assertz(flag(Flag))).

remember_visit(Room) :-
    (visited(Room) -> true ; assertz(visited(Room))).

show_landmarks(village_square) :-
    !,
    writeln('You can talk to the reeve or the herbalist, and rest here.').
show_landmarks(gatehouse) :-
    at(lantern, gatehouse),
    !,
    writeln('A brass lantern glows beneath the blankets.').
show_landmarks(ruined_chapel) :-
    at(sun_medallion, ruined_chapel),
    !,
    writeln('A silver medallion rests upon the altar.').
show_landmarks(old_armory) :-
    alive(oathless_knight),
    !,
    writeln('An armored corpse stands watch over the racks.').
show_landmarks(archive) :-
    at(watch_oath, archive),
    !,
    writeln('A watch oath lies on the lectern.').
show_landmarks(flooded_vault) :-
    at(healing_draught, flooded_vault),
    !,
    writeln('A sealed crystal flask floats inside the coffer.').
show_landmarks(well_house) :-
    \+ flag(bellkeeper_rescued),
    !,
    writeln('Someone below calls for help. Secure a rope, climb down, and talk to the bellkeeper.').
show_landmarks(prison) :-
    flag(bellkeeper_rescued),
    !,
    writeln('Tomas has returned to Greymere. The cell is empty.').
show_landmarks(prison) :-
    !,
    writeln('Tomas, the missing bellkeeper, waits by the ladder. Talk to the bellkeeper.').
show_landmarks(bell_tower) :-
    flag(bells_awakened),
    !,
    writeln('The bells shine with sunlight. The sun seal is broken.').
show_landmarks(inner_sanctum) :-
    alive(morvane),
    !,
    writeln('Lord Morvane stands before it, neither living nor dead, with Greymere''s stolen crown burning above his hand.'),
    (   enemy_ready(morvane)
    ->  writeln('Cinders gather around Morvane. His next attack is charged: guard!')
    ;   true
    ).
show_landmarks(scriptorium) :-
    !,
    (   at(rune_codex, scriptorium)
    ->  writeln('Take the rune codex from the lectern to read Lyra''s signs.')
    ;   true
    ),
    (   flag(searched(scriptorium))
    ->  true
    ;   writeln('Search the floor before climbing to Lyra''s observatory.')
    ).
show_landmarks(observatory) :-
    flag(prism_attuned),
    !,
    writeln('A ray of dawn shines through the aligned telescope. Lyra''s work is complete.').
show_landmarks(observatory) :-
    !,
    writeln('Talk to the astronomer. Bring the star lens, then attune the three signs from the codex.').
show_landmarks(sunken_crypt) :-
    \+ flag(searched(sunken_crypt)),
    !,
    writeln('Something angular glints between the stone fingers. The collapsed stone hand may be worth a search.').
show_landmarks(_).

rescue_bellkeeper :-
    flag(bellkeeper_rescued),
    !,
    writeln('Tomas has already climbed to safety. His thanks still echo in the well.').
rescue_bellkeeper :-
    remember_flag(bellkeeper_rescued),
    assertz(holding(ash_ward)),
    writeln('Tomas climbs your rope to freedom, leaving you his ash ward.'),
    writeln('"It softens Morvane''s fire. When he gathers cinders, guard, then counterattack."'),
    writeln('"The archive records our bells: dawn, dusk, noon. Ring them in that order."').

rune(star, wake).
rune(crown, rule).
rune(wolf, guard).
rune(dawn, illuminate).
rune(ash, remember).

rune_translation([]) --> [].
rune_translation([Word|Words]) -->
    [Rune],
    {rune(Rune, Word)},
    rune_translation(Words).

attunement --> [star, crown, wolf].

translate(Runes) :-
    (   \+ holding(rune_codex)
    ->  writeln('You need Lyra''s rune codex to translate the signs.')
    ;   \+ is_list(Runes)
    ->  writeln('Give the runes in a list, such as translate([star,crown,wolf]).')
    ;   phrase(rune_translation(Words), Runes)
    ->  atomic_list_concat(Words, ' / ', Translation),
        format('The codex reads: ~w.~n', [Translation])
    ;   writeln('The codex contains no translation for that sequence.')
    ).

attune(Runes) :-
    (   \+ here(observatory)
    ->  writeln('There is no star instrument here to attune.')
    ;   flag(prism_attuned)
    ->  writeln('The telescope is already aligned, and the dawn prism is yours.')
    ;   \+ holding(star_lens)
    ->  writeln('The telescope needs its missing star lens. Lyra knows where it lies.')
    ;   \+ is_list(Runes)
    ->  writeln('Name all three signs in a list, in the order taught by the codex.')
    ;   phrase(attunement, Runes)
    ->  retract(holding(star_lens)),
        remember_flag(prism_attuned),
        assertz(holding(dawn_prism)),
        writeln('Star, crown, wolf: the lens turns, and the red star splits into a clean ray of dawn.'),
        writeln('You take the dawn prism from the telescope. Its light will wound and shield you from Morvane.')
    ;   writeln('The lenses grind against one another. Read the codex and try the three signs again.')
    ).

recipe(herbal_tonic, [moonleaf, spring_water], 8, tonic_recipe).
recipe(ember_draught, [ember_dust, spring_water], 10, ember_recipe).

brew(Item) :-
    recipe(Item, Ingredients, _, RecipeFlag),
    !,
    (   \+ flag(RecipeFlag)
    ->  writeln('You do not know this recipe. Ask Mara or Lyra for instruction.')
    ;   here(Room), enemy_here(Room, _)
    ->  writeln('You cannot brew medicine with an enemy watching you.')
    ;   missing_ingredients(Ingredients, []),
        consume_ingredients(Ingredients),
        assertz(holding(Item)),
        record_brew(Item),
        brew_message(Item)
    ;   Item == herbal_tonic
    ->  writeln('You need both moonleaf and spring_water to brew a herbal_tonic.')
    ;   missing_ingredients(Ingredients, Missing),
        format('You are missing ingredients for ~w: ~w.~n', [Item, Missing])
    ).

missing_ingredients(Ingredients, Missing) :-
    findall(
        Ingredient,
        (member(Ingredient, Ingredients), \+ holding(Ingredient)),
        Missing
    ).

consume_ingredients(Ingredients) :-
    forall(member(Ingredient, Ingredients), retract(holding(Ingredient))).

record_brew(herbal_tonic) :- !, remember_flag(tonic_brewed).
record_brew(ember_draught) :- !, remember_flag(brewed_ember).
record_brew(_).

brew_message(herbal_tonic) :-
    !,
    writeln('You steep moonleaf in spring water and bottle a healing tonic.').
brew_message(ember_draught) :-
    writeln('The ember dust turns the water to liquid gold. You bottle an ember draught.').

brew(_) :-
    writeln('You know no such recipe. Mara and Lyra teach different medicines.').

rest :-
    (   here(village_square)
    ->  retractall(player_hp(_)),
        assertz(player_hp(14)),
        writeln('Mara tends your wounds beside the village hearth. Health restored to 14.'),
        show_health
    ;   writeln('You can rest safely only in Greymere village.')
    ).

% The first two notes are explicit states. A wrong note clears the partial
% sequence; the completed ritual is permanent and cannot be undone.
bell(dawn).
bell(noon).
bell(dusk).

ring(Bell) :-
    (   \+ here(bell_tower)
    ->  writeln('There are no ritual bells here. Seek the tower above the archive.')
    ;   \+ bell(Bell)
    ->  writeln('Choose ring(dawn)., ring(noon)., or ring(dusk).')
    ;   flag(bells_awakened)
    ->  writeln('The ritual is complete. The sun seal will remain open.')
    ;   ring_note(Bell)
    ).

ring_note(noon) :-
    flag(bell_dusk),
    !,
    clear_notes,
    remember_flag(bells_awakened),
    writeln('Dawn, dusk, then noon: the bells sing of life renewed. Far below, the sun seal shatters.').
ring_note(dusk) :-
    flag(bell_dawn),
    !,
    retract(flag(bell_dawn)),
    remember_flag(bell_dusk),
    writeln('Dusk answers dawn. One final note must bring rebirth.').
ring_note(dawn) :-
    \+ flag(bell_dawn),
    \+ flag(bell_dusk),
    !,
    remember_flag(bell_dawn),
    writeln('Dawn rings clear. The first light awaits its ending.').
ring_note(_) :-
    clear_notes,
    writeln('The bells clash and fall silent. Begin again; the archive mural gives the order.').

clear_notes :-
    retractall(flag(bell_dawn)),
    retractall(flag(bell_dusk)).

journal :-
    writeln('--- Your journal ---'),
    quest_line(quest_begun, 'The reeve entrusted you with the keep key.',
        'Speak to the reeve in Greymere to begin the search for the crown.'),
    quest_line(bells_awakened, 'The bell ritual has broken the sun seal.',
        'Visit the archive north of the great hall. Its mural explains the tower bells.'),
    quest_line(bellkeeper_rescued, 'Tomas is safe; you earned his protective ash ward.',
        'Optional: find the missing bellkeeper below the well. Bring a rope.'),
    (   \+ alive(oathless_knight), \+ flag(knight_redeemed)
    ->  writeln('[closed] You defeated the knight in battle. His watch is ended.')
    ;   quest_line(knight_redeemed, 'The watch oath restored the knight to himself.',
            'Optional: the archive may hold a peaceful answer to the knight in the armory.')
    ),
    quest_line(tonic_brewed, 'You brewed a moonleaf tonic.',
        'Optional: ask the herbalist about moonleaf and spring water.'),
    quest_line(prism_attuned, 'Lyra''s telescope produced a dawn prism.',
        'Optional: explore east of the archive, meet Lyra, and recover her lens below the flooded vault.'),
    quest_line(brewed_ember, 'You brewed Lyra''s ember draught.',
        'Optional: Lyra can teach you to combine ember dust and spring water.'),
    (   holding(ember_crown)
    ->  writeln('Return the Ember Crown to the reeve in Greymere.')
    ;   writeln('Recover the crown below the keep. Take light and the sun medallion; the warden holds the bone key.')
    ).

quest_line(Flag, Done, Pending) :-
    (flag(Flag) -> format('[done] ~w~n', [Done]) ; format('[open] ~w~n', [Pending])).

world_map :-
    writeln('--- Explored places (paths may still be sealed) ---'),
    forall(visited(Room), map_room(Room)).

map_room(Room) :-
    room_title(Room, Title),
    format('~w~n', [Title]),
    forall(exit(Room, Direction, To), map_exit(Direction, To)).

map_exit(Direction, To) :-
    (visited(To) -> room_title(To, Title) ; Title = 'unexplored'),
    format('  ~w -> ~w~n', [Direction, Title]).

victory_epilogue :-
    (   flag(bellkeeper_rescued)
    ->  writeln('Tomas rings the village bell, and families gather to welcome you home.')
    ;   writeln('The village bell is silent. At dawn, Elowen sends a party to find its missing keeper.')
    ),
    (   flag(knight_redeemed)
    ->  writeln('At the keep, a white wolf banner stirs. The watch can rest at last.')
    ;   writeln('The broken armor in the keep stands as a memorial to its lost watch.')
    ),
    (   flag(prism_attuned)
    ->  writeln('Lyra charts a sky without the red star, then fades contentedly into the dawn.')
    ;   writeln('Above the ruined observatory, Lyra continues her lonely study of the heavens.')
    ),
    nl.

% ---------------------------------------------------------------------------
% Command loop
% ---------------------------------------------------------------------------

% Reject unbound terms before they can select a quest reward or mutate state.
% Graphics keeps its own validation and explanatory message.
do(graphics(Mode)) :-
    !,
    graphics(Mode).
do(Command) :-
    \+ ground(Command),
    !,
    writeln('Use a complete command without variables, such as take(rope).').
do(journal) :- !, journal.
do(map) :- !, world_map.
do(route_to(Room)) :- !, route_to(Room).
do(search) :- !, search.
do(translate(Runes)) :- !, translate(Runes).
do(attune(Runes)) :- !, attune(Runes).
do(rest) :- !, rest.
do(guard) :- !, guard.
do(ring(Bell)) :- !, ring(Bell).
do(brew(Item)) :- !, brew(Item).
do(look) :-
    !,
    look.
do(help) :-
    !,
    help.
do(inventory) :-
    !,
    inventory.
do(status) :-
    !,
    status.
do(go(Direction)) :-
    !,
    go(Direction).
do(take(Item)) :-
    !,
    take(Item).
do(drop(Item)) :-
    !,
    drop(Item).
do(examine(Item)) :-
    !,
    examine(Item).
do(talk(Person)) :-
    !,
    talk(Person).
do(attack) :-
    !,
    attack.
do(use(Item)) :-
    !,
    use(Item).
do(Command) :-
    format('The tale does not understand ~w. Type help. to see the commands.~n',
        [Command]).

loop :-
    nl,
    styled(title, 'What do you do? > ', []),
    flush_output,
    (   read_command(Command)
    ->  handle_command(Command)
    ;   loop
    ).

% A malformed term must not end the adventure. read/1 consumes the rejected
% term; retry at the next prompt while preserving inventory and quest state.
read_command(Command) :-
    catch(read(Command), error(syntax_error(_), _),
        (writeln('That input is not a valid Prolog command. Type it again, ending with a period.'),
         writeln('For graphics, type graphics(on). If you pasted or used arrow keys, try typing it from scratch.'),
         fail)).

handle_command(Command) :-
    (   Command == quit
    ->  farewell
    ;   Command == end_of_file
    ->  farewell
    ;   do(Command),
        continue_story
    ).

continue_story :-
    (   flag(dead)
    ->  ending_death
    ;   flag(victory)
    ->  true
    ;   loop
    ).

main :-
    banner,
    look,
    loop.
