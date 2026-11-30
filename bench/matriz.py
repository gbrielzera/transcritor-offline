"""Roda uma matriz de configurações sobre um áudio e gera tabela comparativa (Markdown + CSV).

Uso:
  python matriz.py AUDIO --gabarito GAB.txt [--termos termos.txt]
                   [--modelos large-v3-turbo-q5_0 large-v3-q5_0 ...] [--sem-vad-tambem]
                   [--inicio S --duracao S] [--threads N]

Cada configuração chama transcrever.py (mesmo pipeline do uso normal). Resultados já
existentes são reaproveitados (use --refazer para forçar).
"""
from __future__ import annotations

import argparse
import csv
import json
import subprocess
import sys
from pathlib import Path

import jiwer

sys.path.insert(0, str(Path(__file__).parent))
from avaliar import contar, normalizar  # noqa: E402
from transcrever import MODELS, RUNS  # noqa: E402

AQUI = Path(__file__).parent
PADRAO = ["large-v3-turbo-q5_0", "large-v3-turbo", "large-v3-q5_0", "large-v3"]


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser()
    ap.add_argument("audio", type=Path)
    ap.add_argument("--gabarito", type=Path, required=True)
    ap.add_argument("--termos", type=Path)
    ap.add_argument("--extenso", action="store_true", help="números por extenso + sem hesitações (CORAA)")
    ap.add_argument("--modelos", nargs="+", default=PADRAO)
    ap.add_argument("--sem-vad-tambem", action="store_true")
    ap.add_argument("--threads", type=int, default=6)
    ap.add_argument("--inicio", type=float)
    ap.add_argument("--duracao", type=float)
    ap.add_argument("--nome", default=None, help="nome do relatório")
    ap.add_argument("--pos", action="store_true", help="avalia também a saída do pós-processador")
    ap.add_argument("--rapido", action="store_true", help="prioridade normal (só quando o PC está livre)")
    ap.add_argument("--vad-extra", default="-vp 400", help="parâmetros extras do VAD (padrão escolhido na varredura)")
    a = ap.parse_args()

    ref = normalizar(a.gabarito.read_text(encoding="utf-8-sig"), a.extenso)
    ref_eq = normalizar(a.gabarito.read_text(encoding="utf-8-sig"), a.extenso, equiv=True)
    termos = []
    if a.termos:
        termos = [l.strip() for l in a.termos.read_text(encoding="utf-8-sig").splitlines() if l.strip() and not l.startswith("#")]

    linhas = []
    for modelo in a.modelos:
        if not (MODELS / f"ggml-{modelo}.bin").exists():
            print(f"[pulando] modelo ausente: {modelo}")
            continue
        for vad in ([True, False] if a.sem_vad_tambem else [True]):
            cmd = [sys.executable, str(AQUI / "transcrever.py"), str(a.audio), "--modelo", modelo, "--threads", str(a.threads)]
            if vad:
                cmd.append("--vad")
            if a.duracao:
                cmd += ["--inicio", str(a.inicio or 0), "--duracao", str(a.duracao)]
            if a.rapido:
                cmd.append("--prioridade-normal")
            cmd.append("--reusar")
            if vad and a.vad_extra:
                cmd += ["--extra", *a.vad_extra.split()]
            r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
            saida_linha = [l for l in r.stdout.splitlines() if l.startswith("Saída: ")]
            if r.returncode != 0 or not saida_linha:
                print(f"[ERRO] {modelo} vad={vad}:\n{r.stdout[-800:]}\n{r.stderr[-800:]}")
                continue
            txt = Path(saida_linha[-1][len("Saída: "):])
            m = json.loads((txt.parent / "metricas.json").read_text(encoding="utf-8"))
            variantes = [("bruto", txt)]
            if a.pos:
                subprocess.run([sys.executable, str(AQUI / "pos_processar.py"), str(txt.with_suffix(".json"))],
                               capture_output=True, check=True)
                variantes.append(("pós", txt.parent / "saida_final.txt"))
            for rotulo, arq in variantes:
                bruto_txt = arq.read_text(encoding="utf-8")
                hyp = normalizar(bruto_txt, a.extenso)
                o = jiwer.process_words(ref, hyp)
                wer_eq = jiwer.wer(ref_eq, normalizar(bruto_txt, a.extenso, equiv=True))
                tot = ac = 0
                for t in termos:
                    n = contar(ref, t)
                    tot += n
                    ac += min(n, contar(hyp, t))
                linha = {
                    "modelo": modelo, "vad": "sim" if vad else "não", "saida": rotulo,
                    "WER": round(o.wer * 100, 2), "WER_equiv": round(wer_eq * 100, 2),
                    "CER": round(jiwer.cer(ref, hyp) * 100, 2),
                    "subst": o.substitutions, "omis": o.deletions, "ins": o.insertions,
                    "termos": f"{ac}/{tot}" if tot else "-",
                    "tempo_s": m["tempo_s"], "x_tempo_real": m["fator_tempo_real"],
                    "ram_mb": m["pico_ram_mb"], "txt": str(arq),
                }
                linhas.append(linha)
                print(f"{modelo:22} vad={linha['vad']:3} {rotulo:5} WER={linha['WER']:6}% WERequiv={linha['WER_equiv']:6}% CER={linha['CER']:6}% "
                      f"ins={linha['ins']:3} omis={linha['omis']:3} tempo={linha['tempo_s']}s "
                      f"({linha['x_tempo_real']}x) RAM={linha['ram_mb']}MB")

    if not linhas:
        return 1
    nome = a.nome or a.audio.stem
    rel_dir = RUNS.parent / "relatorios"
    rel_dir.mkdir(parents=True, exist_ok=True)
    with open(rel_dir / f"{nome}.csv", "w", newline="", encoding="utf-8-sig") as f:
        w = csv.DictWriter(f, fieldnames=list(linhas[0]), delimiter=";")
        w.writeheader()
        w.writerows(linhas)
    cols = [c for c in linhas[0] if c != "txt"]
    md = [f"# Matriz: {nome}", "", f"Áudio: `{a.audio}`  ", f"Gabarito: `{a.gabarito}` ({len(ref.split())} palavras)", "",
          "| " + " | ".join(cols) + " |", "|" + "---|" * len(cols)]
    md += ["| " + " | ".join(str(l[c]) for c in cols) + " |" for l in linhas]
    (rel_dir / f"{nome}.md").write_text("\n".join(md) + "\n", encoding="utf-8")
    print(f"\nRelatório: {rel_dir / (nome + '.md')}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
