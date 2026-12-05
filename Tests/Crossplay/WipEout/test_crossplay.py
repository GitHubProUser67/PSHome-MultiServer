"""Cross-play between WipEout 2048 (PS Vita) and WipEout HD Fury 2.51 (PS3): both use Medius application id 23360 and
meet in the same games. Each player sends what its own game sends (see the README), so the two lobby sequences, game
list filters and ClientInfo messages differ.

HD 2.51 has no handler for 2048's Netify message (class 2, id 0x45) and leaves the game with an error when it
receives one, so the server does not relay Netify to a player whose account is a PS3 one ('<id>+PS3'). Every other
message is relayed as usual, and PS Vita players still get Netify.
"""

import wipeout2048_constants
import wipeouthd_constants
from pshclient.factory import assemble_room
from pshclient.observe import joined_indexes, left_indexes, message_mark, received_payloads
from pshclient.room import wait_until
from wipeout_crossplay_constants import FROM_PS3_MESSAGE, FROM_VITA_MESSAGE, SHARED_APP_MESSAGE

VITA = wipeout2048_constants.PLATFORM
PS3 = wipeouthd_constants.PLATFORM

LISTING_DEADLINE = 10.0  # seconds for a game to appear in the other platform's list
NOTICE_DEADLINE = 5.0  # seconds for the server to tell the others about a player who left cleanly
PEER_DEADLINE = 10.0  # seconds for the players' ClientInfo exchange to give every player its peers
RELAY_DEADLINE = 5.0  # seconds for a message to reach the other players


def everyone_knows_everyone(room) -> bool:
    indexes = {player.dme.index for player in room.players}
    return all(set(player.dme.peers) == indexes - {player.dme.index} for player in room.players)


# ----- game lists


def test_a_game_created_by_hd_is_listed_for_a_2048_player(make_players, title):
    """2048 lists with its own filter (rules set 16); HD's game, created with HD's values, passes it."""
    hd_host = make_players(1, PS3)[0]
    vita = make_players(1, VITA)[0]
    room = assemble_room([hd_host], title.version)

    row = vita.find_game(room.game.name, LISTING_DEADLINE)

    assert row.world_id == room.world_id
    assert (row.rules, row.generic, row.host_type) == (PS3.game.rules, PS3.game.generic, PS3.game.host_type)


def test_a_game_created_by_2048_is_listed_for_an_hd_player(make_players, title):
    """HD lists with its own filter (generic field 5 not 256); 2048's game, created with 2048's values, passes it."""
    vita_host = make_players(1, VITA)[0]
    hd = make_players(1, PS3)[0]
    room = assemble_room([vita_host], title.version)

    row = hd.find_game(room.game.name, LISTING_DEADLINE)

    assert row.world_id == room.world_id
    assert (row.rules, row.generic, row.host_type) == (VITA.game.rules, VITA.game.generic, VITA.game.host_type)


# ----- an HD host with two 2048 guests (one room, observed by these tests)


def test_an_hd_host_and_two_2048_guests_are_in_one_game(shared_room):
    room = shared_room(PS3, VITA, VITA)

    assert {player.world_id for player in room.players} == {room.world_id}
    assert [player.dme.index for player in room.players] == [0, 1, 2]
    wait_until(room.players, lambda: everyone_knows_everyone(room), PEER_DEADLINE, "every player knowing the others")


def test_2048_keeps_receiving_netify_from_an_hd_host_room(shared_room):
    """In a game hosted by HD, Netify between the 2048 players still flows: only the HD player is spared."""
    room = shared_room(PS3, VITA, VITA)
    _, first, second = room.players
    marks = {player.dme.index: message_mark(player) for player in room.players}

    first.dme.send_app_broadcast(wipeout2048_constants.NETIFY_KEEP_ALIVE)
    first.dme.send_app_broadcast(SHARED_APP_MESSAGE)
    wait_until(
        room.players,
        lambda: wipeout2048_constants.NETIFY_KEEP_ALIVE in received_payloads(second, marks[second.dme.index]),
        RELAY_DEADLINE,
        "the second 2048 player receiving Netify",
    )
    wait_until(
        room.players,
        lambda: SHARED_APP_MESSAGE in received_payloads(room.host, marks[room.host.dme.index]),
        RELAY_DEADLINE,
        "the HD host receiving the shared message",
    )

    assert wipeout2048_constants.NETIFY_KEEP_ALIVE not in received_payloads(room.host, marks[room.host.dme.index])


def test_shared_messages_flow_both_ways_by_broadcast(shared_room):
    """A message with an id both games have goes from HD to every 2048 player and from a 2048 player to HD, as a
    broadcast."""
    room = shared_room(PS3, VITA, VITA)
    hd_host, first, second = room.players
    marks = {player.dme.index: message_mark(player) for player in room.players}

    hd_host.dme.send_app_broadcast(FROM_PS3_MESSAGE)
    first.dme.send_app_broadcast(FROM_VITA_MESSAGE)
    wait_until(
        room.players,
        lambda: (
            FROM_PS3_MESSAGE in received_payloads(first, marks[first.dme.index])
            and FROM_PS3_MESSAGE in received_payloads(second, marks[second.dme.index])
            and FROM_VITA_MESSAGE in received_payloads(hd_host, marks[hd_host.dme.index])
        ),
        RELAY_DEADLINE,
        "the broadcasts reaching the other platform",
    )

    assert FROM_VITA_MESSAGE in received_payloads(second, marks[second.dme.index])


# ----- an HD host with one 2048 guest (one room, observed by these tests)


def test_the_host_is_told_about_a_guest_of_the_other_platform(shared_room):
    room = shared_room(PS3, VITA)

    assert joined_indexes(room.host) == [1]
    assert joined_indexes(room.guests[0]) == []


def test_netify_sent_to_an_hd_player_alone_is_not_relayed_either(shared_room):
    """The filter is on the receiver: Netify addressed to the HD player alone (APP_LIST) does not reach it, and a
    shared message sent right after does."""
    room = shared_room(PS3, VITA)
    hd_host, vita_guest = room.players
    mark = message_mark(hd_host)

    vita_guest.dme.send_app_list([hd_host.dme.index], wipeout2048_constants.NETIFY_KEEP_ALIVE)
    vita_guest.dme.send_app_list([hd_host.dme.index], SHARED_APP_MESSAGE)
    wait_until(
        room.players,
        lambda: SHARED_APP_MESSAGE in received_payloads(hd_host, mark),
        RELAY_DEADLINE,
        "the shared message reaching the HD host",
    )

    assert wipeout2048_constants.NETIFY_KEEP_ALIVE not in received_payloads(hd_host, mark)


def test_shared_messages_flow_both_ways_to_one_player(shared_room):
    """APP_LIST, the way the game addresses single players, works from HD to 2048 and from 2048 to HD."""
    room = shared_room(PS3, VITA)
    hd_host, vita_guest = room.players
    marks = {player.dme.index: message_mark(player) for player in room.players}

    hd_host.dme.send_app_list([vita_guest.dme.index], FROM_PS3_MESSAGE)
    vita_guest.dme.send_app_list([hd_host.dme.index], FROM_VITA_MESSAGE)
    wait_until(
        room.players,
        lambda: (
            FROM_PS3_MESSAGE in received_payloads(vita_guest, marks[vita_guest.dme.index])
            and FROM_VITA_MESSAGE in received_payloads(hd_host, marks[hd_host.dme.index])
        ),
        RELAY_DEADLINE,
        "the list messages reaching the other platform",
    )

    relayed = vita_guest.dme.app_messages()[marks[vita_guest.dme.index] :]
    assert {m.sender for m in relayed if m.payload == FROM_PS3_MESSAGE} == {hd_host.dme.index}


# ----- rooms of one test each


def test_a_2048_host_and_two_hd_guests_are_in_one_game(make_room):
    room = make_room(VITA, PS3, PS3)

    assert {player.world_id for player in room.players} == {room.world_id}
    assert [player.dme.index for player in room.players] == [0, 1, 2]
    wait_until(room.players, lambda: everyone_knows_everyone(room), PEER_DEADLINE, "every player knowing the others")


def test_netify_reaches_2048_players_but_not_hd_players(make_room):
    """A 2048 host broadcasts Netify, then a message both games have. Once the HD player has the second one, it has not
    received the first; the other 2048 player received both."""
    room = make_room(VITA, VITA, PS3)
    host, vita_guest, ps3_guest = room.players

    host.dme.send_app_broadcast(wipeout2048_constants.NETIFY_KEEP_ALIVE)
    host.dme.send_app_broadcast(SHARED_APP_MESSAGE)
    wait_until(
        room.players,
        lambda: all(SHARED_APP_MESSAGE in received_payloads(player) for player in (vita_guest, ps3_guest)),
        RELAY_DEADLINE,
        "the shared message reaching both guests",
    )

    assert wipeout2048_constants.NETIFY_KEEP_ALIVE in received_payloads(vita_guest)
    assert wipeout2048_constants.NETIFY_KEEP_ALIVE not in received_payloads(ps3_guest)


# ----- leaving


def test_a_2048_guest_leaving_is_announced_to_the_hd_players(make_room):
    room = make_room(PS3, VITA, PS3)
    leaver = room.guests[0]
    stayers = [player for player in room.players if player is not leaver]

    leaver.leave()
    wait_until(
        stayers,
        lambda: all(left_indexes(player) == [leaver.dme.index] for player in stayers),
        NOTICE_DEADLINE,
        "the disconnect notice reaching the HD players",
    )


def test_an_hd_guest_leaving_is_announced_to_the_2048_players(make_room):
    room = make_room(VITA, PS3, VITA)
    leaver = room.guests[0]
    stayers = [player for player in room.players if player is not leaver]

    leaver.leave()
    wait_until(
        stayers,
        lambda: all(left_indexes(player) == [leaver.dme.index] for player in stayers),
        NOTICE_DEADLINE,
        "the disconnect notice reaching the 2048 players",
    )
