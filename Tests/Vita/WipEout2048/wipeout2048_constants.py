"""WipEout 2048 (PS Vita): every title value the shared pshclient library takes as a parameter, and the title's account
naming rule. The title is in the module name on purpose: `Vita/WipEout2048` is on pytest's `pythonpath`, so its modules
are top-level names and a generic one (`constants`) would collide with a second title's."""

from typing import Tuple

from pshclient.lobby import GameParameters
from pshclient.platform import Platform

TITLE_ID = "PCSA00015"  # NP ticket service id is UP9000-<TITLE_ID>_00
APP_ID = 23360  # Medius application id (0x5B40)
MEDIUS_VERSION = 113  # CLIENT_HELLO version word; SERVER_HELLO must report at least this
WORLD_ID = 1  # world id of the MUIS and account server connects
# the account server's ticket login takes version 2.x tickets and drops the connection on 4.0
LOGIN_TICKET_VERSION = "2.1"


def account_credentials(online_id: str) -> Tuple[str, str]:
    """The account name and password a PS Vita client derives from its online id: '<id>+Vita' and '<id>'."""
    return online_id + "+Vita", online_id


# WipEout 2048's "Netify" keep-alive: class 2, id 0x45, type 5, 10 bytes in all. The game broadcasts it about once a
# second while it is in a game (WipEout HD 2.51 registers no message with that id, see Crossplay/WipEout).
NETIFY_KEEP_ALIVE = bytes([0x02, 0x45, 0x05]) + bytes(7)

# The DME connect's READY message: [start option, receive flags]. The game sends 0x0E and 0x05 (broadcast and single
# messages); the server adds the list and notification flags the game relies on without ever asking for them.
DME_START_OPTION = 0x0E
DME_RECV_FLAGS = 0x05

# A game as the game's multiplayer lobby creates it (online game, host type 5 = Medius client-server with aux UDP).
GAME_MIN_PLAYERS = 1
GAME_MAX_PLAYERS = 8
GAME_LEVEL = 3  # track id
GAME_SKILL = 2  # speed class
GAME_RULES = 0x10  # game type
GAME_GENERIC_FIELDS = (1, 0, 0, 0, 0, 0, 0, 0)  # field 1 = weapons on
GAME_HOST_TYPE = 5
# SetGameListFilter the game sends before listing: (field, mask, operator, baseline). The values are an assumption: the
# game's own were not read.
GAME_LIST_FILTERS = ((6, 0xFFFFFFFF, 2, 0x10),)
GAME_NAME_PREFIX = (
    "W2048 room test"  # the game shows the text before the last '~'; a suffix after it makes the name unique
)
ROOM_SIZE = 4  # players needed for a campaign race

# The ClientInfo message every player sends the players it knows: 0x4C bytes, the name first (name and length ASSUMED
# from the room tests' history; only the length is known from the game).
CLIENT_INFO_LENGTH = 0x4C

PLATFORM = Platform(
    label="WipEout 2048 (PS Vita)",
    id_prefix="w2048",
    credentials=account_credentials,
    channel_list=True,
    game_list_filters=GAME_LIST_FILTERS,
    game_list_page_size=10,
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
    client_info_prefix=b"",
    client_info_length=CLIENT_INFO_LENGTH,
)
