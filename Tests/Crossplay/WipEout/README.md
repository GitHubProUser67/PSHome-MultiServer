# WipEout 2048 <-> WipEout HD Fury 2.51 cross-play tests

WipEout 2048 (PS Vita) and WipEout HD Fury 2.51 (PS3) use the same Medius application id (23360) and meet in the same
game lists. This is the only WipEout cross-play pairing. Each player is a scripted client that sends what its own game
sends; the title values are in `Vita/WipEout2048/wipeout2048_constants.py` and `PS3/WipEoutHD/wipeouthd_constants.py`
(read both before this one), each as a `pshclient.platform.Platform`. The two accounts differ only in the name suffix
(`<id>+Vita` and `<id>+PS3`), which is how the server tells the platforms apart.

## Layout

- `wipeout_crossplay_constants.py`: the application messages both games have (class 2, id 0x38, the ship stream), with
  distinct bodies to tell relayed messages apart.
- `conftest.py`: `title`, `platform` (2048's, the default of `make_players`) and `make_room(*platforms)`: a game whose
  players are of the platforms named, the first one hosting. Players log in one after another, in room order.
- `test_crossplay.py`: the tests below.

## What the tests check

- **Game lists:** a game HD creates is listed to a 2048 player with 2048's filter (rules set 16), and a game 2048 creates is
  listed to an HD player with HD's filter (generic field 5 not 256); the rows repeat what each creator sent. Both pass.
- **Hosting both ways:** HD host with 2048 guests and 2048 host with HD guests: the same world, DME indexes 0, 1, 2, every
  player learns every peer, the host is told about a guest of the other platform.
- **Netify:** 2048 broadcasts a Netify message (class 2, id 0x45; HD 2.51 has no handler and leaves the game with NetError
  2500). The server (commit 84c7766, `DMEObject.UnhandledAppMessages`) does not relay it to a `+PS3` account, broadcast or
  addressed to that player alone, and relays everything else, to 2048 players too, also in a game hosted by HD.
- **Shared messages (02 38):** HD to 2048 and 2048 to HD, by broadcast and by APP_LIST (the way the game sends to single
  players), with the sender's DME index.
- **Leaving:** a 2048 guest leaving is announced to the HD players, an HD guest to the 2048 players.

## What is assumed

HD's and 2048's lobby sequences, filters and DME values are those listed in the two title READMEs, with their ASSUMED
items. For the mix: each platform sends its own ClientInfo-shaped message on a peer notice (HD's 78 bytes, 2048's 0x4C),
and answers the first one it receives only from its own platform (the answer is not simulated across platforms), so peers
across platforms are learned from the server's notices and from sender indexes. Netify is sent from 2048 only; HD sends
none. The relay of a message with an id only one game has (HD's game-info, 2048's ship-info) is not tested: the server does
not read bodies and the bodies are not known.

Run: `pytest Crossplay` from `Tests/` (about 3 minutes).
