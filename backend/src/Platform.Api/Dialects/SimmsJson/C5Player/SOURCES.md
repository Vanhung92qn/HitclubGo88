# Where player.png comes from

One 570 x 278 image, cut from the client's own C5 atlases (the eight bundles are byte for byte the same in both portals' clients). The
folders are under the client's `assets/subgames/`. A region is `x y w h` in its atlas; "rot" is one the atlas stores turned a quarter:
its w and h are the picture's own. Its place in player.png is `ART` in player.js.

| ART | Atlas | Sprite | Region |
|---|---|---|---|
| session | c5_xocdialivebigwin/Sprites/XocDiaGui_atlas0.png | c5_session | 2998 532 175 73 rot |
| soundOn | the same | xdlbw_sound | 180 1818 35 34 (in 35 x 35) |
| soundOff | the same | ic-sound-off | 824 802 20 26 rot |
| r, w | the same | xdlbw_resultdot_r, _w | 1566 917 109 109; 1676 917 109 109 |
| tip1 | the same | c5_tip_01 (each tip in 86 x 60) | 1247 1417 50 60 |
| tip2 | the same | c5_tip_02 | 556 1541 33 60 |
| tip3 | the same | c5_tip_03 | 414 1378 65 60 rot |
| tip4 | the same | c5_tip_04 | 1394 1315 69 53 rot |
| tip5 | the same | c5_tip_05 | 1247 1354 62 50 rot |
| tip6 | the same | c5_tip_06 | 2858 1237 63 59 |
| tip7 | the same | c5_tip_07 | 1394 1385 62 53 rot |
| tip8 | the same | c5_tip_08 | 319 1619 75 49 rot |
| tip9 | the same | c5_tip_09 | 675 1256 74 32 rot |
| tip10 | the same | c5_tip_10 | 2229 1237 86 60 |
| tip11 | the same | c5_tip_11 | 90 1682 86 47 rot |
| tip12 | the same | c5_tip_12 | 2229 1298 86 59 |
| sb1 to sb6 | c5_sicbobigwin/Sprites/SicboBigWinGui_atlas0.png | dice_1 to dice_6 (40 x 40) | 1694 1713; 1698 1607; 1893 1387; 1934 1387; 1975 1425; 1807 1421 |
| ga | c5_baucua103/Sprites/BauCua103Gui_atlas0.png | ga (each face in 41 x 41) | 1716 1764 40 40 |
| nai | the same | nai | 1674 1745 39 41 rot |
| bau | the same | bau | 1904 1720 39 39 |
| ca | the same | ca | 1674 1785 39 40 rot |
| tom | the same | tom | 1953 1702 38 40 rot |
| cua | the same | cua | 1766 1722 41 40 |
| ring | c5_rongho/Sprites/RongHoGui_atlas0.png | rh_scorering | 673 1452 110 109 |
