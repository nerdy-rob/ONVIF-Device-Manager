# live555 as used by ODM

- Release 2026.12.29, from Debian's `liblivemedia_2026.12.29.orig.tar.gz`
  (sha256 `be952cbae8c7dc50eb31487ddccc122fb8acfc5dc5039e404f2a0bdf3495cb16`, listed in the
  signed `liblivemedia_2026.12.29-1.dsc`).
- Licence: LGPL version 3 or later (`COPYING.LESSER`). The 2013 copy it replaces was
  LGPL 2.1 or later.
- Only the four libraries ODM links are kept. The test programs, servers and makefile
  configurations were left out.
- One change to the source: in `liveMedia/MediaSession.cpp`, ONVIF metadata packets are delivered one by
  one (search for "ODM:"). `MetadataFramer` in odm.player.media joins them. Repeat it on every update.
- Built with `NO_OPENSSL` (no RTSPS or SRTP, as before) and `NO_STD_LIB` (event loop flags are
  `volatile char`). Every project that includes these headers must define both the same way.
- The blocking calls that ODM used (`describeURL`, `setupMediaSubsession` and so on) no longer exist in
  live555. `RtspConnection.hpp` in odm.player.lib provides them on top of the asynchronous ones.
