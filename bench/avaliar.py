"""Compara transcrições (hipóteses) com um gabarito revisado à mão.

Uso:
  python avaliar.py GABARITO.txt HIP1.txt [HIP2.txt ...] [--termos termos.txt]

- WER/CER calculados após normalização igual para todos (minúsculas, sem pontuação,
  sem timestamps [hh:mm:ss], espaços colapsados). Acentos são MANTIDOS (erro de acento conta).
- --termos: lista (um por linha) de nomes, siglas, termos técnicos e números a conferir.
  Para cada termo: quantas vezes aparece no gabarito e quantas a hipótese acertou.
"""
from __future__ import annotations

import argparse
import re
import sys
import unicodedata
from pathlib import Path

import jiwer

TS = re.compile(r"\[\d{1,2}:\d{2}(?::\d{2})?(?:[.,]\d+)?\]")
PONT = re.compile(r"[^\w\s]", re.UNICODE)


def normalizar(t: str, extenso: bool = False, equiv: bool = False) -> str:
    """extenso=True: números por extenso + sem hesitações (convenção do CORAA).
    equiv=True: além disso, iguala formas coloquiais ('cê' = 'você', 'nũ' = 'não') e remove fragmentos."""
    t = unicodedata.normalize("NFC", t)
    t = TS.sub(" ", t)
    t = re.sub(r"\[inaud[ií]vel[^\]]*\]", " ", t, flags=re.IGNORECASE)
    if extenso:
        from normalizacao_pt import para_extenso
        t = para_extenso(t)
    t = t.lower()
    t = PONT.sub(" ", t)
    t = re.sub(r"\s+", " ", t).strip()
    if extenso:
        from normalizacao_pt import sem_hesitacoes
        t = sem_hesitacoes(t)
    if equiv:
        from normalizacao_pt import equivalencias
        t = equivalencias(t)
    return t


def contar(texto_norm: str, termo: str) -> int:
    alvo = normalizar(termo)
    return len(re.findall(rf"(?<!\w){re.escape(alvo)}(?!\w)", texto_norm)) if alvo else 0


def main() -> None:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser()
    ap.add_argument("gabarito", type=Path)
    ap.add_argument("hipoteses", type=Path, nargs="+")
    ap.add_argument("--termos", type=Path)
    ap.add_argument("--extenso", action="store_true", help="números por extenso + sem hesitações (CORAA)")
    a = ap.parse_args()

    ref = normalizar(a.gabarito.read_text(encoding="utf-8-sig"), a.extenso)
    termos = []
    if a.termos:
        termos = [l.strip() for l in a.termos.read_text(encoding="utf-8-sig").splitlines() if l.strip() and not l.startswith("#")]

    print(f"Gabarito: {a.gabarito}  ({len(ref.split())} palavras)\n")
    print(f"{'hipótese':60} {'WER':>7} {'CER':>7} {'subst':>6} {'omis':>6} {'ins':>6}")
    for h in a.hipoteses:
        hyp = normalizar(h.read_text(encoding="utf-8-sig"), a.extenso)
        o = jiwer.process_words(ref, hyp)
        cer = jiwer.cer(ref, hyp)
        nome = str(h)[-60:]
        print(f"{nome:60} {o.wer:7.2%} {cer:7.2%} {o.substitutions:6} {o.deletions:6} {o.insertions:6}")
        if termos:
            tot = ac = 0
            faltas = []
            for t in termos:
                n_ref, n_hyp = contar(ref, t), contar(hyp, t)
                if n_ref:
                    tot += n_ref
                    ac += min(n_ref, n_hyp)
                    if n_hyp < n_ref:
                        faltas.append(f"{t} ({n_hyp}/{n_ref})")
            if tot:
                print(f"    termos críticos: {ac}/{tot} acertos ({ac/tot:.0%})" + (f" | faltaram: {', '.join(faltas)}" if faltas else ""))
    print("\nObs.: inserções altas em trechos de silêncio indicam alucinação; confira o texto.")


if __name__ == "__main__":
    main()
