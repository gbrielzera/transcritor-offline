"""2ª passada do glossário — etapa de SELEÇÃO.

A partir da transcrição da 1ª passada (sem prompt), escolhe no glossário grande só os termos
foneticamente parecidos com algo que foi ouvido. Esses termos viram o prompt da 2ª passada,
que re-decodifica o ÁUDIO (o texto nunca é editado diretamente).

Uso:
  python selecionar_termos.py saida.json glossario.txt [--limiar 0.72] [--max 25] -o selecionados.txt
"""
from __future__ import annotations

import argparse
import json
import re
import sys
import unicodedata
from difflib import SequenceMatcher
from pathlib import Path


def chave_fonetica(t: str) -> str:
    """Chave aproximada de pronúncia em PT-BR (heurística simples, sem dependências)."""
    t = unicodedata.normalize("NFD", t.lower())
    t = "".join(c for c in t if unicodedata.category(c) != "Mn")  # sem acentos
    t = re.sub(r"[^a-z0-9 ]", "", t)
    regras = [
        (r"ph", "f"), (r"th", "t"), (r"sch", "x"), (r"sh", "x"), (r"ch", "x"),
        (r"lh", "li"), (r"nh", "ni"), (r"qu([ei])", r"k\1"), (r"gu([ei])", r"g\1"),
        (r"c([ei])", r"s\1"), (r"ç", "s"), (r"ss", "s"), (r"z", "s"), (r"c", "k"), (r"q", "k"),
        (r"w", "u"), (r"y", "i"), (r"x", "s"), (r"^h", ""), (r" h", " "), (r"j", "g"),
        (r"(.)\1+", r"\1"),  # letras dobradas
        (r"e\b", "i"), (r"o\b", "u"),  # vogais finais átonas
    ]
    for a, b in regras:
        t = re.sub(a, b, t)
    return t.replace(" ", "")


def palavras_ouvidas(json_path: Path) -> list[str]:
    d = json.loads(json_path.read_text(encoding="utf-8"))
    texto = " ".join(s["text"] for s in d["transcription"])
    return re.findall(r"[\wÀ-ÿ-]+", texto)


def selecionar(ouvidas: list[str], glossario: list[str], limiar: float, maximo: int) -> list[tuple[str, float, str]]:
    # n-gramas de 1 a 3 palavras do que foi ouvido (termos como "Power BI" ou siglas soletradas)
    grams = []
    for n in (1, 2, 3):
        for i in range(len(ouvidas) - n + 1):
            g = " ".join(ouvidas[i:i + n])
            grams.append((g, chave_fonetica(g)))
    escolhidos = []
    for termo in glossario:
        kt = chave_fonetica(termo)
        if len(kt) < 2:
            continue
        melhor, origem = 0.0, ""
        for g, kg in grams:
            if abs(len(kg) - len(kt)) > max(2, len(kt) // 2):
                continue
            r = SequenceMatcher(None, kt, kg).ratio()
            if r > melhor:
                melhor, origem = r, g
        # termos curtos (siglas de 2-3 letras) exigem casamento mais forte
        lim = max(limiar, 0.85) if len(kt) <= 3 else limiar
        if melhor >= lim:
            escolhidos.append((termo, round(melhor, 2), origem))
    escolhidos.sort(key=lambda x: -x[1])
    return escolhidos[:maximo]


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser()
    ap.add_argument("json", type=Path)
    ap.add_argument("glossario", type=Path)
    ap.add_argument("--limiar", type=float, default=0.72)
    ap.add_argument("--max", type=int, default=25)
    ap.add_argument("-o", "--saida", type=Path, required=True)
    a = ap.parse_args()

    gl = [l.strip() for l in a.glossario.read_text(encoding="utf-8-sig").splitlines() if l.strip() and not l.startswith("#")]
    sel = selecionar(palavras_ouvidas(a.json), gl, a.limiar, a.max)
    a.saida.write_text("\n".join(t for t, _, _ in sel) + "\n", encoding="utf-8")
    for t, r, g in sel:
        print(f"  {t:15} ← '{g}' ({r})")
    print(f"{len(sel)} de {len(gl)} termos selecionados → {a.saida}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
