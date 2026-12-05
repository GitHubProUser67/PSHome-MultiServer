"""WipEout HD Fury 2.51 (PS3) logging in: the universe server names the account server, the account server registers
and logs in '<id>+PS3', and the client takes the steps HD takes in the lobby (which differ from WipEout 2048's: no
channel list, a JoinLeastPopulatedChannel, empty buddy and ignore lists)."""

import pytest
import wipeouthd_constants as title_constants
from pshclient import medius
from pshclient.errors import ReplyTimeoutError
from pshclient.lobby import LobbyClient
from pshclient.ticket import build_ticket

account_credentials = title_constants.account_credentials


def test_universe_entry_points_at_the_account_server(universe, horizon):
    """HD reads the account server's address from the MUIS reply; a login can only work if it is the account server."""
    assert universe.status == medius.Status.SUCCESS
    assert (universe.dns, universe.port) == (horizon.host, horizon.mas_port)


def test_muis_speaks_a_protocol_version_at_least_hds(muis, title):
    """HD sends CLIENT_HELLO version 113 and refuses an older server."""
    assert muis.handshake.hello.version >= title.version


def test_registration_of_a_new_ps3_account_succeeds(mas_session, online_id):
    name, password = account_credentials(online_id)

    assert name == online_id + "+PS3"
    assert mas_session.register(name, password).status == medius.Status.SUCCESS


def test_login_of_an_unknown_ps3_account_creates_it(mas_session, online_id):
    """HD logs in without registering first; the server creates the account on that first login."""
    name, password = account_credentials(online_id)

    reply = mas_session.login(name, password)

    assert reply.status == medius.Status.SUCCESS
    assert reply.account_id > 0
    assert reply.connection.addresses[0].port == 10078  # the lobby server


def test_login_reaches_the_lobby_server(shared_logged_in):
    assert shared_logged_in.mls.handshake.complete.value == 1


def test_player_info_succeeds(shared_logged_in):
    assert shared_logged_in.mls.get_player_info(shared_logged_in.account.account_id).status == medius.Status.SUCCESS


def test_hd_lobby_steps_succeed(make_players):
    """HD's own order: player info, buddy list, NP id, ignore list, server time, locations, JoinLeastPopulatedChannel,
    account stats, game list filter. `make_players` runs them and raises on any status that is not a success."""
    (player,) = make_players(1)

    assert player.logged_in.mls.handshake.complete.value == 1


@pytest.mark.xfail(
    strict=True,
    raises=ReplyTimeoutError,
    reason="Horizon answers BuddySetList with an IgnoreSetListResponse and IgnoreSetList with a BuddySetListResponse "
    "(its handlers are swapped; seen on a real HD 2.51 session), so the answer the SDK names never arrives",
)
def test_buddy_list_is_answered_with_a_buddy_list_response(logged_in):
    lobby = LobbyClient(logged_in.mls.connection, logged_in.session_key, title_constants.APP_ID)

    assert lobby.set_buddy_list(answer_as_the_server_does=False).status == medius.Status.SUCCESS


@pytest.mark.legacy_path
def test_ticket_login_accepts_a_ticket_with_hds_service_id(mas_session, ticket):
    """Exercises MediusTicketLogin, which HD does not use (it logs in with name and password); a ticket with HD's EP
    service id must be accepted like 2048's UP one."""
    assert mas_session.ticket_login(ticket).status == medius.Status.SUCCESS


def test_ticket_builder_carries_hds_service_id(online_id):
    assert title_constants.NP_SERVICE_ID.encode() in build_ticket(
        online_id, title_constants.TITLE_ID, service_id=title_constants.NP_SERVICE_ID
    )
