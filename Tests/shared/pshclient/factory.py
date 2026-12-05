"""Independent players and the game rooms made of them, for any platform.

`PlayerFactory.make` logs new accounts in one after another and `assemble_room` puts players in one game in the order
the game does it. Both take every title value from a `Platform`, so one test can mix platforms.
"""

import logging
import uuid
from dataclasses import dataclass
from typing import Dict, List, Tuple

from . import rt
from .lobby import GameParameters, LobbyClient
from .login import TitleParameters, log_in
from .platform import Platform
from .room import Player, service, wait_until

log = logging.getLogger(__name__)

SETTLE_DEADLINE = 10.0  # seconds for the server to finish counting every player into the game
LISTING_DEADLINE = 10.0  # seconds for a game to appear in the list after its host's WorldReport


class PlayerFactory:
    """Makes independent players and closes every socket of every player it made."""

    def __init__(self, host: str, muis_port: int, title: TitleParameters):
        self.host, self.muis_port, self.title = host, muis_port, title
        self.made: List[Player] = []

    def make_one(self, platform: Platform) -> Player:
        online_id = platform.id_prefix + uuid.uuid4().hex[:8]
        logged_in = log_in(self.host, self.muis_port, self.title, online_id, platform.credentials, close_mas_first=True)
        player = Player(
            online_id,
            logged_in,
            LobbyClient(logged_in.mls.connection, logged_in.session_key, self.title.app_id),
            platform,
        )
        self.made.append(player)  # before the lobby steps, so a failure in them still closes the sockets
        player.enter_lobby()
        return player

    def make(self, count: int, platform: Platform) -> List[Player]:
        """`count` new accounts, each logged in the way the game does (the account server connection is closed before
        the lobby server is connected) and taken through the platform's lobby steps up to the game list.

        Deliberately one login after another, never in parallel. Four first logins of new accounts started at the same
        moment on a freshly started server timed out in about 2 of 5 runs: the account server never answered one
        AccountLogin (its log showed 3 of 4 "LOGGING IN", then "Destroying Client"). That is an open server issue, not
        test noise, and these tests are about the game room, not login concurrency, so they avoid it. Logging in
        serially costs about 12 s per room test. A test of concurrent logins belongs in test_login.py, as an xfail
        until the server issue is settled."""
        return [self.make_one(platform) for _ in range(count)]

    def close(self) -> None:
        for player in reversed(self.made):
            player.close()


@dataclass
class Room:
    """A game with its players, all connected to its DME. players[0] is the host (the player who created it)."""

    world_id: int
    game: GameParameters
    players: List[Player]

    @property
    def host(self) -> Player:
        return self.players[0]

    @property
    def guests(self) -> List[Player]:
        return self.players[1:]


def assemble_room(players: List[Player], version: int) -> Room:
    """Put `players` in one game, in the order the game does it, with the first player's platform's game parameters. The
    first creates the game, joins it, connects to its DME and posts its WorldReport; the others find the game in the
    list (with their own platform's filter), read its GameInfo, join it and connect to the DME. On return the server
    has counted all of them into the game (the host has been notified of every guest). `version` is the Medius version
    of the DME connect."""
    host, guests = players[0], players[1:]
    template = host.platform.game
    game = GameParameters(
        f"{template.name}~{uuid.uuid4().hex[:4]}",
        template.min_players,
        template.max_players,
        template.level,
        template.skill,
        template.rules,
        template.generic,
        template.host_type,
    )
    world_id = host.create_game(game)
    host.join_game(world_id, game)
    host.connect_dme(version)
    host.publish_game(game.name, LISTING_DEADLINE)
    for guest in guests:
        row = guest.find_game(game.name, LISTING_DEADLINE)
        guest.join_game(row.world_id, game)
        guest.connect_dme(version)
    wait_until(
        players,
        lambda: len(host.dme.notices(rt.SERVER_CONNECT_NOTIFY)) == len(guests),
        SETTLE_DEADLINE,
        "the host being notified of every guest",
    )
    return Room(world_id, game, players)


class SharedRooms:
    """Rooms that several tests of one module observe, built on first use and closed when the module ends.

    A room is shared only by tests that read it (who was told about whom, what the lobby counts, what a message they
    send themselves causes) and leave it as it was; a test that leaves, drops or ends the game takes a fresh room.
    `get` services every player first, so the echoes and pings that arrived while other tests ran are answered and the
    server does not take the players for vanished ones."""

    def __init__(self, factory: PlayerFactory, version: int):
        self.factory, self.version = factory, version
        self.rooms: Dict[Tuple[str, ...], Room] = {}

    def get(self, *platforms: Platform) -> Room:
        key = tuple(platform.label for platform in platforms)
        if key not in self.rooms:
            players = [self.factory.make_one(platform) for platform in platforms]
            self.rooms[key] = assemble_room(players, self.version)
        room = self.rooms[key]
        service(room.players, 0)
        return room
