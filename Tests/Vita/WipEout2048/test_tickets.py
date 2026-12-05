"""The version 4.0 tickets the client builds have the PS Vita layout: a root item (tag 0) with a u32 size holding the
body (0x3000, u32 size) and the footer (0x3002); the status is a UInt item with the age in its top byte; an entitlement
list (0x3010, u32 size) ends the body, optionally followed by a cookie item (0x3012).

The expected bytes are the reference vectors of the layout (fixed inputs: online id w2048test01, now = 1700000000000 ms,
issued an hour before and expiring an hour after, cookie 01020304). The account server's ticket login takes only 2.x
tickets, so these tests need no server."""

import struct

import wipeout2048_constants as title_constants
from pshclient.ticket import HOUR_MS, build_ticket

ONLINE_ID = "w2048test01"
NOW_MS = 1700000000000
COOKIE = bytes.fromhex("01020304")
ROOT_ITEM_HEADER_LENGTH = 10  # u16 version, u16 padding, u16 tag 0, u32 size
BODY_ITEM_HEADER_LENGTH = 6  # u16 tag 0x3000, u32 size
FOOTER_ITEM_TAG = 0x3002

REFERENCE_4_0 = bytes.fromhex(
    "400000000000000000ec3000000000b600080020101112131415161718191a1b1c1d1e1f202122232425262728292a2b"
    "2c2d2e2f0001000400000100000700080000018bcfae7980000700080000018bd01c5680000200080000001234567890"
    "000400207732303438746573743031000000000000000000000000000000000000000000000800046762000000040004"
    "61310000000800185550393030302d5043534130303031355f303000000000003011000407d001010001000414000000"
    "3010000000003002002c000800045343454100080020f4a3c5d7e8f9a0b1c2d3e4f5061728394a5b6c7d02180f1e2d3c"
    "4b5a69788796"
)

REFERENCE_4_0_WITH_COOKIE = bytes.fromhex(
    "400000000000000000f43000000000be00080020101112131415161718191a1b1c1d1e1f202122232425262728292a2b"
    "2c2d2e2f0001000400000100000700080000018bcfae7980000700080000018bd01c5680000200080000001234567890"
    "000400207732303438746573743031000000000000000000000000000000000000000000000800046762000000040004"
    "61310000000800185550393030302d5043534130303031355f303000000000003011000407d001010001000414000000"
    "30100000000030120004010203043002002c000800045343454100080020f4a3c5d7e8f9a0b1c2d3e4f5061728394a5b"
    "6c7d02180f1e2d3c4b5a69788796"
)


def build_reference_ticket(cookie=None):
    return build_ticket(
        ONLINE_ID,
        title_constants.TITLE_ID,
        issued_ms=NOW_MS - HOUR_MS,
        expires_ms=NOW_MS + HOUR_MS,
        version="4.0",
        cookie=cookie,
    )


def test_4_0_ticket_matches_the_reference_layout():
    assert build_reference_ticket() == REFERENCE_4_0


def test_4_0_ticket_with_a_cookie_matches_the_reference_layout():
    assert build_reference_ticket(COOKIE) == REFERENCE_4_0_WITH_COOKIE


def test_4_0_ticket_sizes_lead_from_the_root_item_to_the_footer():
    """The server finds the footer by following the body item's size, so the sizes must add up to the ticket."""
    ticket = build_reference_ticket(COOKIE)

    version, padding, root_tag, root_size = struct.unpack_from(">HHHI", ticket)
    body_tag, body_size = struct.unpack_from(">HI", ticket, ROOT_ITEM_HEADER_LENGTH)
    footer_start = ROOT_ITEM_HEADER_LENGTH + BODY_ITEM_HEADER_LENGTH + body_size
    footer_tag, footer_size = struct.unpack_from(">HH", ticket, footer_start)

    assert (version, padding, root_tag) == (0x4000, 0, 0)
    assert root_size == len(ticket) - ROOT_ITEM_HEADER_LENGTH
    assert body_tag == 0x3000
    assert footer_tag == FOOTER_ITEM_TAG
    assert footer_start + 4 + footer_size == len(ticket)
