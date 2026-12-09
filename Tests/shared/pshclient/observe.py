"""What a test reads off a room's players: who each one was told about, when, and what the lobby counts. Reads only; the
asserting is the test's."""

import time
from typing import List

from . import rt
from .room import Player

LOBBY_COUNT_DEADLINE = 5.0  # seconds for a WorldReport to show in the lobby's player count


def joined_indexes(player: Player) -> List[int]:
    """DME indexes of the players the server announced to `player` as connected, in the order announced."""
    return [notice.index for notice in player.dme.notices(rt.SERVER_CONNECT_NOTIFY)]


def left_indexes(player: Player) -> List[int]:
    """DME indexes of the players the server announced to `player` as disconnected, in the order announced."""
    return [notice.index for notice in player.dme.notices(rt.SERVER_DISCONNECT_NOTIFY)]


def notice_time(player: Player, index: int) -> float:
    """When `player` received the disconnect notice naming DME `index`."""
    for item, notice in zip(
        (item for item in player.dme.received if item.frame_id == rt.SERVER_DISCONNECT_NOTIFY),
        player.dme.notices(rt.SERVER_DISCONNECT_NOTIFY),
    ):
        if notice.index == index:
            return item.time
    raise AssertionError(f"{player.name} received no disconnect notice for DME index {index}")


def received_payloads(player: Player, since: int = 0) -> List[bytes]:
    """The payloads of the application messages relayed to `player`, leaving out the first `since` of them (a count
    taken earlier with `message_mark`, so a test sharing a room reads only what arrived after its own start)."""
    return [message.payload for message in player.dme.app_messages()][since:]


def message_mark(player: Player) -> int:
    """How many application messages `player` has received so far; pass it as `since` to read what comes after."""
    return len(player.dme.app_messages())


def lobby_player_count(world_id: int, reporter: Player, observer: Player, count: int) -> int:
    """The player count the lobby shows for game `world_id` after the host-side `reporter` posts a WorldReport: the
    server updates it only on a report (the game posts one every 28 s). Posts and asks every 0.25 s until it shows
    `count`, at most LOBBY_COUNT_DEADLINE seconds; returns the last count seen."""
    end = time.monotonic() + LOBBY_COUNT_DEADLINE
    while True:
        reporter.post_world_report(count)
        players = observer.lobby.game_info(world_id).players
        if players == count or time.monotonic() > end:
            return players
        time.sleep(0.25)  # the named, bounded poll for the server to process the report
