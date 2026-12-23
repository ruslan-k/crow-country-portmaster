#!/usr/bin/env python3
"""Zero out non-zero AssetBundle m_Crc values in Addressables catalog.json
(preserving exact UTF-16LE byte offsets inside m_ExtraDataString) so bundles
whose shaders/textures were converted for GLES3/ASTC load cleanly."""
import base64
import json
import re
import struct
import sys


def patch_catalog(path: str) -> int:
    with open(path, "r", encoding="utf-8") as f:
        cat = json.load(f)

    extra = bytearray(base64.b64decode(cat["m_ExtraDataString"]))
    pos = 0
    patched = 0

    while pos < len(extra):
        otype = extra[pos]
        if otype != 7:
            raise ValueError(f"Unsupported ExtraDataString object type {otype} at {pos}")
        al = extra[pos + 1]
        p = pos + 2 + al
        cl = extra[p]
        p = p + 1 + cl
        jl = struct.unpack_from("<I", extra, p)[0]
        p += 4
        js = extra[p : p + jl].decode("utf-16le")

        def repl(m: re.Match) -> str:
            nonlocal patched
            digits = m.group(1)
            if digits == "0":
                return m.group(0)
            patched += 1
            return '"m_Crc":0' + (" " * (len(digits) - 1))

        new_js = re.sub(r'"m_Crc":(\d+)', repl, js)
        new_bytes = new_js.encode("utf-16le")
        assert len(new_bytes) == jl, f"Byte length changed ({len(new_bytes)} != {jl})"
        extra[p : p + jl] = new_bytes
        pos = p + jl

    if patched:
        cat["m_ExtraDataString"] = base64.b64encode(bytes(extra)).decode("ascii")
        with open(path, "w", encoding="utf-8") as f:
            json.dump(cat, f, separators=(",", ":"))
    print(f"patch_catalog: {path}: zeroed {patched} bundle CRC(s)")
    return patched


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("Usage: patch_catalog.py <catalog.json>")
    patch_catalog(sys.argv[1])
