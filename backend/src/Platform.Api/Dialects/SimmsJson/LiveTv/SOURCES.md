# Where the picture and the gifts come from

The owner's choice, 27/12: HITCLUB's own two dealer tables, playing as the game opens.

## The picture (picture.js)

| Table | Stream | Server |
|---|---|---|
| Live Tài Xỉu 2305 | `txhit` | `wss://plz4.naconsmwms.site/wslive/txhit` |
| Live Xóc Đĩa 2306 | `xdhit` | `wss://plz4.naconsmwms.site/wslive/xdhit` |

- HITCLUB's own page answers only to HITCLUB's domains (its ticket carries the domain and the address). This server is neither HITCLUB's nor
  ours: it sends the two tables on, with no ticket, to whoever opens the socket. It was found in the public pages of v.hitclubs.irish, a copy
  of the older client that plays both tables this way (`/livestream/taixiulivepre.html`, `/livestream/xocdialive.html`), read as a visitor.
- Nobody owes us this server. When it stops, the TV says it is connecting again and keeps trying, slower and slower; the rounds, the bets and
  the jackpots go on, none of them reading anything here.
- **It has been silent since 29/12** (first measured about 01:30, again at 02:50): the socket opens on plz1 to plz5, for both tables, and not one
  byte comes. v.hitclubs.irish has moved to v.hitclubs.guru; its two pages name the same server and the same streams, and opened in a browser
  they stand empty too, so the picture stopped at its source. The day it sends again the TV plays by itself; should that page name another
  server, change `SERVER` in picture.js and `connect-src` of `@genbTvPicture` in `deploy/portal/Caddyfile`, then measure as below.
- What it sends (measured 27/12): nanocosmos H5Live 4.18, H.264 and AAC in fMP4, 1920 x 1080 at 30 frames a second. The clock in the picture
  was one to eight seconds behind.
- The player is nanocosmos's own, from its maker's address, version 4 as it stands on the day: no copy of it is in this repository.
- What the server can learn: the player's own address and browser, as any site a page loads from does. Not this portal's name (a page without
  an origin says `Origin: null`, and no referrer is sent) and nothing of the login (the TV takes the client's tokens off its address, and the
  picture's page is never given them).

## The gifts (gifts.png)

The client's own sprites `tipDealerItem_1` to `tipDealerItem_13` of `assets/_atlas/TaiXiuLive.plist`, 70 x 60 each, side by side in the order
of their `iId`. The two clients' atlases hold the same pictures.
