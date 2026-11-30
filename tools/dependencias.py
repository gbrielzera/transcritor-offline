"""Lista as DLLs importadas por cada .exe/.dll de uma pasta (tabela de importação PE, sem dependências externas).

Uso: python dependencias.py PASTA
Mostra, para cada DLL externa (que não está na própria pasta), quem precisa dela. Serve para garantir que o
pacote portátil não depende de nada que precise ser instalado no PC alvo (ex.: runtime do Visual C++).
"""
from __future__ import annotations

import struct
import sys
from pathlib import Path


def importacoes(caminho: Path) -> list[str]:
    d = caminho.read_bytes()
    if d[:2] != b"MZ":
        return []
    pe = struct.unpack_from("<I", d, 0x3C)[0]
    nsec = struct.unpack_from("<H", d, pe + 6)[0]
    tam_opc = struct.unpack_from("<H", d, pe + 20)[0]
    opc = pe + 24
    pe64 = struct.unpack_from("<H", d, opc)[0] == 0x20B
    dirs = opc + (112 if pe64 else 96)
    secoes = []
    for i in range(nsec):
        s = opc + tam_opc + i * 40
        vsize, va, rsize, raw = struct.unpack_from("<IIII", d, s + 8)
        secoes.append((va, max(vsize, rsize), raw))

    def off(rva: int) -> int | None:
        for va, tam, raw in secoes:
            if va <= rva < va + tam:
                return raw + rva - va
        return None

    def nome(rva: int) -> str:
        o = off(rva)
        return d[o:d.index(b"\0", o)].decode("ascii", "replace") if o is not None else "?"

    nomes = []
    # diretório 1 = imports (20 bytes por entrada, nome no offset 12); 13 = delay imports (32 bytes, nome no offset 4)
    for indice, passo, campo in ((1, 20, 12), (13, 32, 4)):
        rva = struct.unpack_from("<I", d, dirs + indice * 8)[0]
        o = off(rva) if rva else None
        while o is not None:
            n = struct.unpack_from("<I", d, o + campo)[0]
            if not n:
                break
            nomes.append(nome(n))
            o += passo
    return nomes


def main() -> int:
    pasta = Path(sys.argv[1])
    arquivos = [p for p in pasta.iterdir() if p.suffix.lower() in (".exe", ".dll")]
    locais = {p.name.lower() for p in arquivos}
    externas: dict[str, list[str]] = {}
    for a in arquivos:
        for dll in importacoes(a):
            chave = dll.lower()
            if chave not in locais and not chave.startswith(("api-ms-win-", "ext-ms-")):
                externas.setdefault(chave, []).append(a.name)
    for dll, quem in sorted(externas.items()):
        print(f"{dll:28} <- {', '.join(sorted(quem)[:6])}{' …' if len(quem) > 6 else ''}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
