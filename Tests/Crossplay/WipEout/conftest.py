"""Fixtures for the WipEout 2048 <-> WipEout HD cross-play tests. Both games use one Medius application, so `title` is
the shared one and `platform` (the default of `make_players`) is WipEout 2048's; the tests name the HD platform where
they need it. Rooms are assembled in the order of the players: the first one hosts."""

from typing import Callable, List

import pytest
import wipeout2048_constants
import wipeouthd_constants
from pshclient.factory import Room, assemble_room
from pshclient.login import TitleParameters
from pshclient.platform import Platform
from pshclient.room import Player

VITA = wipeout2048_constants.PLATFORM
PS3 = wipeouthd_constants.PLATFORM
RoomFactory = Callable[..., Room]


@pytest.fixture(scope="session")
def title() -> TitleParameters:
    return TitleParameters(
        wipeout2048_constants.APP_ID, wipeout2048_constants.MEDIUS_VERSION, wipeout2048_constants.WORLD_ID
    )


@pytest.fixture(scope="session")
def platform() -> Platform:
    return VITA


@pytest.fixture
def make_room(make_players, title: TitleParameters) -> RoomFactory:
    """`make_room(host_platform, guest_platform, ...)`: a game whose players are of the platforms named, in that order
    (the first hosts); a platform may be repeated. Each platform's players log in one after another, in room order."""

    def make(*platforms: Platform) -> Room:
        players: List[Player] = [make_players(1, platform)[0] for platform in platforms]
        return assemble_room(players, title.version)

    return make
