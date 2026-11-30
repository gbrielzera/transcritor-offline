"""Verifica a integridade dos modelos em D:\\TranscritorDev\\models contra os SHA-1 oficiais
publicados em https://github.com/ggml-org/whisper.cpp/blob/master/models/README.md
(o app final fará o mesmo, com SHA-256 calculado por nós na primeira verificação)."""
from __future__ import annotations

import hashlib
import sys
from pathlib import Path

MODELS = Path(r"D:\TranscritorDev\models")
OFICIAL_SHA1 = {
    "ggml-large-v3.bin": "ad82bf6a9043ceed055076d0fd39f5f186ff8062",
    "ggml-large-v3-q5_0.bin": "e6e2ed78495d403bef4b7cff42ef4aaadcfea8de",
    "ggml-large-v3-turbo.bin": "4af2b29d7ec73d781377bfd1758ca957a807e941",
    "ggml-large-v3-turbo-q5_0.bin": "e050f7970618a659205450ad97eb95a18d69c9ee",
}


def hashes(p: Path) -> tuple[str, str]:
    s1, s256 = hashlib.sha1(), hashlib.sha256()
    with open(p, "rb") as f:
        for bloco in iter(lambda: f.read(8 * 2**20), b""):
            s1.update(bloco)
            s256.update(bloco)
    return s1.hexdigest(), s256.hexdigest()


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    ok = True
    for nome, esperado in OFICIAL_SHA1.items():
        p = MODELS / nome
        if not p.exists():
            print(f"AUSENTE   {nome}")
            continue
        sha1, sha256 = hashes(p)
        status = "OK" if sha1 == esperado else "CORROMPIDO"
        ok &= status == "OK"
        print(f"{status:9} {nome:30} {p.stat().st_size/2**20:8.0f} MiB  sha256={sha256}")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
