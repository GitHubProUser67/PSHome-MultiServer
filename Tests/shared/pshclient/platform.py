"""A platform: everything that differs between the game clients that share a Medius application, as one value.

A title directory builds its `Platform` from its constants module; the shared fixtures, `Player` and `PlayerFactory`
take it as a parameter, so a test can mix players of several platforms (cross-play) without any title value in this
library.
"""

from dataclasses import dataclass
from typing import Callable, Tuple

from .lobby import GameParameters

Credentials = Callable[[str], Tuple[str, str]]  # online id -> (account name, password)


@dataclass(frozen=True)
class Platform:
    """One game client: how it logs in, what it does in the lobby, the game it creates and its DME values."""

    label: str  # for messages only
    id_prefix: str  # new online ids start with it (3 to 16 characters in all)
    credentials: Credentials
    channel_list: bool  # True: ChannelList, JoinChannel and SetLobbyWorldFilter; False: JoinLeastPopulatedChannel
    game_list_filters: Tuple[Tuple[int, int, int, int], ...]  # SetGameListFilter: field, mask, operator, baseline
    game_list_page_size: int
    game: GameParameters  # the game this client creates (its name is replaced by a unique one)
    dme_start_option: int
    dme_recv_flags: int
    client_info_prefix: bytes
    client_info_length: int
