"""Fixtures for the WipEout HD tests: the title's parameters, its platform, tickets and a ready game room. The server,
accounts, clients and the player factory are shared (`pshclient.fixtures`)."""

from typing import List

import pytest
import wipeouthd_constants as title_constants
from pshclient.factory import Room, SharedRooms, assemble_room
from pshclient.login import TitleParameters
from pshclient.platform import Platform
from pshclient.room import Player
from pshclient.ticket import build_ticket


@pytest.fixture(scope="session")
def title() -> TitleParameters:
    return TitleParameters(title_constants.APP_ID, title_constants.MEDIUS_VERSION, title_constants.WORLD_ID)


@pytest.fixture(scope="session")
def platform() -> Platform:
    return title_constants.PLATFORM


@pytest.fixture
def ticket(online_id: str) -> bytes:
    """A valid NP ticket for `online_id` with HD's service id (EP9000-BCES00664_00)."""
    return build_ticket(
        online_id,
        title_constants.TITLE_ID,
        version=title_constants.LOGIN_TICKET_VERSION,
        service_id=title_constants.NP_SERVICE_ID,
    )


@pytest.fixture
def room(make_players, title: TitleParameters) -> Room:
    """Four WipEout HD players in one game (see `assemble_room`)."""
    players: List[Player] = make_players(title_constants.ROOM_SIZE)
    return assemble_room(players, title.version)


@pytest.fixture
def shared_room(shared_rooms: SharedRooms, platform: Platform) -> Room:
    """The module's one game of four WipEout HD players, for tests that only observe it (see `SharedRooms`); a test that
    changes the game takes `room`."""
    return shared_rooms.get(*[platform] * title_constants.ROOM_SIZE)
