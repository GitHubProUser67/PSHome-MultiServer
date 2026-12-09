"""WipEout 2048 (PS Vita) and WipEout HD Fury 2.51 (PS3) cross-play: the messages both games have. Each game's own
values are in `wipeout2048_constants` and `wipeouthd_constants`."""

# Application messages both games have: class 2, id 0x38 (the ship state stream); the server does not read the body.
# Different bodies tell one relayed message from another.
SHARED_APP_MESSAGE = bytes([0x02, 0x38]) + bytes(14)
FROM_PS3_MESSAGE = bytes([0x02, 0x38]) + bytes([0x03]) * 14
FROM_VITA_MESSAGE = bytes([0x02, 0x38]) + bytes([0x05]) * 14
