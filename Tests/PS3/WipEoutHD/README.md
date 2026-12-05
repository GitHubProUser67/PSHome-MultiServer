# WipEout HD Fury 2.51 tests

WipEout HD Fury 2.51 (PS3, EU disc BCES00664) shares Medius application id 23360 with WipEout 2048. These tests drive the
server with scripted HD clients only: HD players with HD players. HD with 2048 is in `Crossplay/WipEout`.

The values come from the server's RT trace of real HD 2.51 sessions (RPCS3, accounts `<id>+PS3`, client TCP port
correlated per session). A value the trace does not show is marked ASSUMED in `wipeouthd_constants.py` or here.

## Layout

- `wipeouthd_constants.py`: every title value (title id, application id 23360, Medius version 113, world id 1), the
  account rule (`<id>+PS3` / `<id>`), HD's game and game list filter, the DME values, HD's player-info message shape and
  `PLATFORM`, all of it as one `pshclient.platform.Platform`.
- `conftest.py`: `title`, `platform`, `ticket` (HD's NP service id `EP9000-BCES00664_00`) and `room` (four HD players in
  one game). The shared fixtures (`make_players`, `logged_in`, ...) come from `pshclient/fixtures.py`.
- `test_login.py`: universe entry, registering and logging in `<id>+PS3`, the lobby server, HD's lobby steps, the NP ticket
  with HD's service id (`legacy_path`: HD logs in by name, not ticket).
- `test_game_room.py`: four HD players in one game: joining, notices, peers, player-info messages, the DME relaying every
  HD message, a guest leaving, the host leaving.

## What an HD player sends (as traced)

1. MUIS: CLIENT_HELLO version 113, CONNECT_TCP world 1, GetUniverseInformation. Then MAS: SessionBegin,
   DnasSignaturePost, SetLocalizationParams, AccountLogin as `<id>+PS3` (registering first when the account is new; the
   server also creates it on the first login). The account server connection is closed before the lobby server is connected.
2. MLS, in HD's order: PlayerInfo, BuddySetList (empty), NpIdPost, IgnoreSetList (empty), GetServerTime, GetLocations,
   **JoinLeastPopulatedChannel** (answered with status 9, "already in the least populated channel"), AccountUpdateStats.
   HD does not list the channels, joins no channel by id and does not set a lobby world filter. HD sends PlayerInfo and
   BuddySetList in one multi-message frame; the client sends them one after another (ASSUMED equivalent).
3. Game list filter (HD sets it just before it lists; the client sets it at the end of its lobby steps, ASSUMED equivalent):
   generic field 5 (0x0C) not equal (5) to 256, mask -1. The list asks for 64 rows.
4. The host: CreateGame (the same message as 2048's: class LobbyExt id 0x2F) with MinPlayers 1, MaxPlayers 8, GameLevel
   1493080313, skill 0, rules 16, generic fields 1,0,0,5,1,0,0,1, host type 5 (ClientServerUDP); JoinGame on the world;
   the DME connect; WorldReport. A guest: GetGames (64 rows), GameInfo, JoinGame, the DME connect.
5. DME connect: CLIENT_HELLO 113, CLIENT_CONNECT_TCP_AUX_UDP, READY_REQUIRE, READY_TCP `[0x0E, flags]`, the aux UDP leg,
   CONNECT_COMPLETE. The trace shows StartOpt 14 and RecvFlag 37 on every DME connect, 2048's as well, so 37 is probably
   what the server holds after it adds its flags; the client sends 0x05 like 2048 (ASSUMED).
6. HD's own player-info message is class 2 id 1 (`02 01`, then the online id and more, 78 bytes in the trace); on
   a notice of a new peer each player sends it to its peers. The prefix and the length are from the trace; the layout after
   the name is not known and is sent as zeros (ASSUMED).

Not sent, on purpose: SET_RECV_FLAG, the game-info message (class 2 id 0), the timebase queries, FindWorldByName, and HD's
NetShipInfo messages: no test needs them, and the server does not read the bodies of the messages it relays.

## Server behaviour seen

- Horizon answers BuddySetList with an IgnoreSetListResponse and IgnoreSetList with a BuddySetListResponse; both carry
  the status at offset 0x15 (no padding after the message id), unlike every other reply. HD does not wait on them (it sends
  the two in one frame and goes on), so the client accepts the swapped types; the test that waits for the SDK's pairing is
  an `xfail` (strict).

Run: `pytest PS3/WipEoutHD` from `Tests/` (about 4 minutes: four HD logins per room test, one after another).
