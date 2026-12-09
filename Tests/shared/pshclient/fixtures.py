"""pytest fixtures every title uses, loaded as a plugin by `Tests/conftest.py`. A title directory defines one fixture,
`platform` (a `pshclient.platform.Platform` built from its constants), and the fixtures here do the rest."""

import uuid
from typing import Callable, Iterator, List

import pytest

from . import rt
from .factory import PlayerFactory, SharedRooms
from .login import LoggedIn, MasClient, TitleParameters, connect_mas, log_in, start_session
from .muis import MuisClient, UniverseInfo
from .platform import Platform
from .room import Player

MakePlayers = Callable[..., List[Player]]


@pytest.fixture
def online_id(platform: Platform) -> str:
    """A new online id (3 to 16 characters) so that no test depends on accounts left by another run."""
    return platform.id_prefix + uuid.uuid4().hex[:8]


@pytest.fixture
def muis(horizon, title: TitleParameters) -> Iterator[MuisClient]:
    """A MUIS client that has completed the connection handshake."""
    with MuisClient(horizon.host, horizon.muis_port, title.app_id, title.version, title.world_id) as client:
        client.connect()
        yield client


@pytest.fixture(scope="module")
def universe(horizon, title: TitleParameters) -> Iterator[UniverseInfo]:
    """The first universe entry the MUIS lists."""
    with MuisClient(horizon.host, horizon.muis_port, title.app_id, title.version, title.world_id) as client:
        client.connect()
        yield client.get_universe()


@pytest.fixture
def mas(horizon, title: TitleParameters) -> Iterator[MasClient]:
    """An account server connection with no session started."""
    client = connect_mas(horizon.host, horizon.muis_port, title)
    yield client
    client.close()


@pytest.fixture
def mas_session(mas: MasClient) -> MasClient:
    """An account server connection with a session begun and the localization set, ready for a login."""
    start_session(mas)
    return mas


@pytest.fixture
def logged_in(horizon, title: TitleParameters, platform: Platform, online_id: str) -> Iterator[LoggedIn]:
    """A client that logged in (registering a new account) and is connected to the lobby server."""
    client = log_in(horizon.host, horizon.muis_port, title, online_id, platform.credentials)
    yield client
    client.close()


@pytest.fixture
def make_players(horizon, title: TitleParameters, platform: Platform) -> Iterator[MakePlayers]:
    """`make_players(n)` makes n independent players of the title's platform; `make_players(n, other_platform)` makes
    players of another one (cross-play). Every socket of every player made is closed when the test ends."""
    factory = PlayerFactory(horizon.host, horizon.muis_port, title)

    def make(count: int, of_platform: Platform = platform) -> List[Player]:
        return factory.make(count, of_platform)

    yield make
    factory.close()


@pytest.fixture(scope="module")
def shared_rooms(horizon, title: TitleParameters) -> Iterator[SharedRooms]:
    """The rooms the tests of one module share (see `SharedRooms`); every socket is closed when the module ends."""
    factory = PlayerFactory(horizon.host, horizon.muis_port, title)
    yield SharedRooms(factory, title.version)
    factory.close()


@pytest.fixture(scope="module")
def _module_login(horizon, title: TitleParameters, platform: Platform) -> Iterator[LoggedIn]:
    client = log_in(
        horizon.host, horizon.muis_port, title, platform.id_prefix + uuid.uuid4().hex[:8], platform.credentials
    )
    yield client
    client.close()


@pytest.fixture
def shared_logged_in(_module_login: LoggedIn) -> LoggedIn:
    """A logged-in client the module's tests share, for tests that only ask the lobby server something and change
    nothing a later test reads (a test that ends the session or needs its own account takes `logged_in`). Answers the
    echoes that arrived while other tests ran, as the game does."""
    connection = _module_login.mls.connection
    for frame in connection.read_frames(0):
        if frame.id == rt.SERVER_ECHO:
            connection.send(rt.CLIENT_ECHO, frame.payload)
    return _module_login
