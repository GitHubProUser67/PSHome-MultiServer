"""WipEout HD Fury 2.51 (PS3, BCES00664): every title value the shared pshclient library takes as a parameter, and the
title's account naming rule. Values come from the server's RT trace of real HD 2.51 sessions (RPCS3, account
'<id>+PS3'); a value the trace does not show is marked ASSUMED. The title is in the module name on purpose (see
`wipeout2048_constants`)."""

from typing import Tuple

from pshclient.lobby import GameParameters
from pshclient.platform import Platform

TITLE_ID = "BCES00664"
NP_SERVICE_ID = (
    "EP9000-BCES00664_00"  # the service id of HD's NP tickets (EU disc); HD logs in with a name, not a ticket
)
APP_ID = 23360  # same Medius application id as WipEout 2048 (trace: ApplicationID:23360)
MEDIUS_VERSION = 113  # trace: RT_MSG_CLIENT_HELLO Version: 113
WORLD_ID = 1  # trace: RT_MSG_CLIENT_CONNECT_TCP TargetWorldId: 1
LOGIN_TICKET_VERSION = "2.1"  # ASSUMED: the account server takes the same ticket versions whatever the title


def account_credentials(online_id: str) -> Tuple[str, str]:
    """The account name and password HD derives from its online id: '<id>+PS3' and '<id>' (trace:
    MediusAccountLoginRequest USERNAME:RPCS3_ckRd5Xvwb4+PS3 PASS:RPCS3_ckRd5Xvwb4)."""
    return online_id + "+PS3", online_id


# The DME connect's READY message: [start option, receive flags]. Trace: StartOpt 14, RecvFlag 37 on every DME connect
# (2048's and HD's alike, so 37 is probably what the server holds after adding its flags). ASSUMED: HD sends what 2048
# sends, 0x05, and the server adds the rest.
DME_START_OPTION = 0x0E
DME_RECV_FLAGS = 0x05

# The game HD creates (trace: MediusCreateGameRequest MinPlayers:1 MaxPlayers:8 GameLevel:1493080313 PlayerSkillLevel:0
# RulesSet:16 GenericField1..8: 1,0,0,5,1,0,0,1 GameHostType:MGCLGameHostClientServerUDP). The names in the trace are
# '<online id> <three digits>'.
GAME_MIN_PLAYERS = 1
GAME_MAX_PLAYERS = 8
GAME_LEVEL = 1493080313
GAME_SKILL = 0
GAME_RULES = 16
GAME_GENERIC_FIELDS = (1, 0, 0, 5, 1, 0, 0, 1)
GAME_HOST_TYPE = 5  # MGCLGameHostClientServerUDP
GAME_NAME_PREFIX = "HD room test"
# Trace: MediusSetGameListFilterRequest FilterField MEDIUS_FILTER_GENERIC_FIELD_5 (0x0C) Mask -1 ComparisonOperator
# NOT_EQUALS (5) BaselineValue 256; the list requests ask for 64 rows (PageSize: 64).
GAME_LIST_FILTERS = ((0x0C, 0xFFFFFFFF, 5, 256),)
GAME_LIST_PAGE_SIZE = 64
ROOM_SIZE = 4

# HD's own player-info message (class 2, id 1 in the trace: APP_LIST payload '02 01' + the online id + more, 78 bytes
# in all). ASSUMED: the layout after the id is only the first 16 name bytes here, the rest zero.
CLIENT_INFO_PREFIX = bytes([0x02, 0x01])
CLIENT_INFO_LENGTH = 78

PLATFORM = Platform(
    label="WipEout HD Fury 2.51 (PS3)",
    id_prefix="whd",
    credentials=account_credentials,
    channel_list=False,
    game_list_filters=GAME_LIST_FILTERS,
    game_list_page_size=GAME_LIST_PAGE_SIZE,
    game=GameParameters(
        GAME_NAME_PREFIX,
        GAME_MIN_PLAYERS,
        GAME_MAX_PLAYERS,
        GAME_LEVEL,
        GAME_SKILL,
        GAME_RULES,
        GAME_GENERIC_FIELDS,
        GAME_HOST_TYPE,
    ),
    dme_start_option=DME_START_OPTION,
    dme_recv_flags=DME_RECV_FLAGS,
    client_info_prefix=CLIENT_INFO_PREFIX,
    client_info_length=CLIENT_INFO_LENGTH,
)
