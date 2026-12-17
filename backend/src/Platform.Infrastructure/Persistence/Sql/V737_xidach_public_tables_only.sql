-- Xì Dách plays public tables alone (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2D-solo; the lead's V737, EF 20261221080000). The solo
-- table - one player's, three hands - was Xì Dách Hoàng Gia's (422), which V733 took away; Xì Dách 2422 has none. From this version the
-- family's code knows no solo table and no hand but a player's one: it writes kind 1, solo false and hand 0, and reads a hand, a bet and a
-- move by its player. Nothing changes here: the columns, their CHECKs, the solo branches of V260's triggers and the keys that hold hand_no
-- stay until step 4, which drops them together.
--
-- Refused, nothing changed, while a row says otherwise - a solo table, a solo round, or a hand, a bet or a move on a hand other than 0:
-- the code of this version would read it as a public one.

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM game.xidach_table WHERE kind <> 1) THEN
        RAISE EXCEPTION 'Xi Dach: a solo table exists: this version plays public tables alone';
    END IF;

    IF EXISTS (SELECT 1 FROM game.xidach_round WHERE solo) THEN
        RAISE EXCEPTION 'Xi Dach: a solo round exists: this version plays public tables alone';
    END IF;

    IF EXISTS (SELECT 1 FROM game.xidach_hand WHERE hand_no <> 0) THEN
        RAISE EXCEPTION 'Xi Dach: a hand row names a hand other than 0: this version reads a hand by its player';
    END IF;

    IF EXISTS (SELECT 1 FROM game.xidach_bet WHERE hand_no <> 0) THEN
        RAISE EXCEPTION 'Xi Dach: a bet names a hand other than 0: this version reads a bet by its player';
    END IF;

    IF EXISTS (SELECT 1 FROM game.xidach_move WHERE hand_no <> 0) THEN
        RAISE EXCEPTION 'Xi Dach: a move names a hand other than 0: this version reads a move by its player';
    END IF;
END
$$;
