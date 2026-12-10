#!/usr/bin/env python3
"""Original test-only LR35902 program; no logo, firmware, art or external ROM.

With BIOS disabled, holds a battery-backed byte at A000. A writes 0x42,
B writes 0x24; neither input leaves the byte untouched, including on reboot.
All code and data are generated here. Not a commercial-game compatibility test.
"""
import hashlib
import pathlib
import sys


def generate():
    rom = bytearray(32768)
    rom[0x100:0x104] = bytes.fromhex('00 c3 50 01')
    # Minimal format-detection marker; the rest of the logo region is blank.
    rom[0x104:0x108] = bytes.fromhex('ce ed 66 66')
    rom[0x134:0x13f] = b'SHOAL PROBE'
    rom[0x147:0x14a] = bytes([3, 0, 2])  # MBC1 + RAM + battery, 32 KiB ROM, 8 KiB RAM
    code = bytes.fromhex(
        'f3 31 fe ff 3e 0a ea 00 00 '  # interrupts off, stack, enable SRAM
        '3e 10 e0 00 '                # select buttons
        'f0 00 cb 47 20 05 3e 42 ea 00 a0 '  # A -> 42
        'f0 00 cb 4f 20 05 3e 24 ea 00 a0 '  # B -> 24
        '18 e4')                      # repeat polling from 015a
    rom[0x150:0x150+len(code)] = code
    checksum = 0
    for value in rom[0x134:0x14d]:
        checksum = (checksum-value-1) & 255
    rom[0x14d] = checksum
    checksum = sum(rom) & 65535
    rom[0x14e:0x150] = checksum.to_bytes(2, 'big')
    return bytes(rom)


if __name__ == '__main__':
    data = generate()
    pathlib.Path(sys.argv[1]).write_bytes(data)
    print(hashlib.sha256(data).hexdigest())
