"""Four WipEout HD Fury 2.51 players in one game: HD with HD. Each player sends what HD sends (see the README): its
lobby steps, a plain CreateGame or GameInfo and JoinGame, the DME connect, and on leaving the DME disconnect and the
lobby reports. Waits are bounded polls on what the server sends (`wait_until`)."""

import wipeouthd_constants as title_constants
from pshclient import medius, rt
from pshclient.observe import (
    joined_indexes,
    left_indexes,
    lobby_player_count,
    received_payloads,
)
from pshclient.room import wait_until

NOTICE_DEADLINE = 5.0  # seconds for the server to tell the others about a player who left cleanly
TEARDOWN_DEADLINE = 10.0  # seconds for the server to close the DME connections of a game it ended
PEER_DEADLINE = 10.0  # seconds for the players' ClientInfo exchange to give every player its peers
RELAY_DEADLINE = 5.0  # seconds for a message to reach the other players
HOST_INDEX = 0  # the first player to connect to a game's DME gets index 0

# Messages HD sends in a game (class 2): distinct bodies so each can be recognised where it arrives.
STREAM_MESSAGE = bytes([0x02, 0x38]) + bytes(14)


def test_four_hd_players_are_in_one_game(shared_room):
    """Every player joined the same lobby game and holds a different DME index (0 for the host, then in join order)."""
    assert {player.world_id for player in shared_room.players} == {shared_room.world_id}
    assert [player.dme.index for player in shared_room.players] == [0, 1, 2, 3]


def test_the_game_is_listed_with_the_values_hd_created_it_with(shared_room):
    """HD's game list filter (generic field 5 not 256) lets the game through, and its row repeats the values HD sent."""
    game = shared_room.game
    row = shared_room.guests[0].find_game(game.name, 5.0)

    assert (row.min_players, row.max_players, row.level, row.skill, row.rules) == (
        game.min_players,
        game.max_players,
        game.level,
        game.skill,
        game.rules,
    )
    assert row.generic == game.generic
    assert row.host_type == game.host_type


def test_the_lobby_counts_four_players(shared_room):
    assert lobby_player_count(shared_room.world_id, shared_room.host, shared_room.guests[0], 4) == 4


def test_server_announces_a_joiner_to_the_players_already_in_the_game(shared_room):
    """Three notices for the host, then two, one and none: the server announces a joiner only to those already in."""
    host, first, second, third = shared_room.players
    wait_until(
        shared_room.players, lambda: len(joined_indexes(first)) == 2, NOTICE_DEADLINE, "notices at the first guest"
    )
    wait_until(
        shared_room.players, lambda: len(joined_indexes(second)) == 1, NOTICE_DEADLINE, "notices at the second guest"
    )

    assert joined_indexes(host) == [1, 2, 3]
    assert joined_indexes(first) == [2, 3]
    assert joined_indexes(second) == [3]
    assert joined_indexes(third) == []


def test_every_player_learns_all_peers(shared_room):
    """After HD's player-info exchange each player's peer set is exactly the other three DME indexes; the last joiner,
    announced nobody, learned all three from the sender index of the messages it received."""
    everyone = {player.dme.index for player in shared_room.players}
    wait_until(
        shared_room.players,
        lambda: all(set(player.dme.peers) == everyone - {player.dme.index} for player in shared_room.players),
        PEER_DEADLINE,
        "every player knowing the other three",
    )
    last = shared_room.players[-1]
    assert {message.sender for message in last.dme.app_messages()} == everyone - {last.dme.index}


def test_players_send_hds_player_info_to_each_other(shared_room):
    """The player-info message starts with HD's class and id (02 01) and names the sender."""
    indexes = {player.dme.index: player for player in shared_room.players}
    wait_until(
        shared_room.players,
        lambda: all(
            {m.sender for m in player.dme.app_messages() if len(m.payload) == title_constants.CLIENT_INFO_LENGTH}
            == set(indexes) - {player.dme.index}
            for player in shared_room.players
        ),
        PEER_DEADLINE,
        "every player receiving a player-info message from the other three",
    )
    for player in shared_room.players:
        for message in player.dme.app_messages():
            if len(message.payload) == title_constants.CLIENT_INFO_LENGTH:
                expected = title_constants.CLIENT_INFO_PREFIX + indexes[message.sender].dme.name.encode()[:16]
                assert message.payload.rstrip(b"\x00") == expected


def test_the_dme_relays_every_hd_message_between_hd_players(shared_room):
    """Nothing is dropped between two '+PS3' players: a broadcast reaches the three others, a list message reaches
    the one it names, with the sender's index."""
    host, first, second, third = shared_room.players
    host.dme.send_app_broadcast(STREAM_MESSAGE)
    wait_until(
        shared_room.players,
        lambda: all(STREAM_MESSAGE in received_payloads(guest) for guest in (first, second, third)),
        RELAY_DEADLINE,
        "the broadcast reaching every guest",
    )
    second_message = bytes([0x02, 0x38]) + bytes([0x07]) * 14
    third.dme.send_app_list([first.dme.index], second_message)
    wait_until(
        shared_room.players,
        lambda: second_message in received_payloads(first),
        RELAY_DEADLINE,
        "the list message reaching its target",
    )

    assert second_message not in received_payloads(second)
    assert {m.sender for m in first.dme.app_messages() if m.payload == second_message} == {third.dme.index}


def test_a_guest_leaving_is_announced_to_the_other_three(room):
    leaver = room.guests[1]
    stayers = [player for player in room.players if player is not leaver]

    leaver.leave()
    wait_until(
        stayers,
        lambda: all(left_indexes(player) == [leaver.dme.index] for player in stayers),
        NOTICE_DEADLINE,
        "the disconnect notice reaching the other three",
    )

    assert lobby_player_count(room.world_id, room.host, room.guests[0], 3) == 3


def test_the_host_leaving_ends_the_game_for_the_others(room):
    """HD's host leaves with an EndGameReport (its game record counts no players): the others are told, then the
    server closes their DME connections and forgets the game."""
    host, guests = room.host, room.guests

    host.leave()
    wait_until(
        guests,
        lambda: all(HOST_INDEX in left_indexes(guest) for guest in guests),
        NOTICE_DEADLINE,
        "the disconnect notice for the host reaching the guests",
    )
    wait_until(
        guests, lambda: all(guest.dme.peer_closed for guest in guests), TEARDOWN_DEADLINE, "the server closing the DME"
    )

    assert guests[0].lobby.game_info(room.world_id).status == medius.Status.GAME_NOT_FOUND
    assert rt.SERVER_DISCONNECT_NOTIFY in {item.frame_id for item in guests[0].dme.received}
