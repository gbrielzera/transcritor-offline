"""Varredura de parâmetros do VAD: mede WER em fala real (CORAA) E alucinação em silêncio/ruído.
Um bom ajuste precisa ganhar nos dois — não adianta recuperar fala se voltar a inventar texto.

Uso: python varrer_vad.py [--modelo large-v3-turbo-q5_0] [--audios minas_gerais recife ...]
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
from pathlib import Path

import jiwer

sys.path.insert(0, str(Path(__file__).parent))
from avaliar import normalizar  # noqa: E402

AQUI = Path(__file__).parent
CORAA = Path(r"D:\TranscritorDev\coraa")
ALUC = Path(r"D:\TranscritorDev\amostras\alucinacao")

CONFIGS = {
    "sem VAD": None,
    "VAD padrão": [],
    "pad 200 ms": ["-vp", "200"],
    "pad 400 ms": ["-vp", "400"],
    "silêncio mín 500 ms": ["-vsd", "500"],
    "fala mín 100 ms": ["-vspd", "100"],
    "limiar 0.35": ["-vt", "0.35"],
    "pad 400 + sil 500": ["-vp", "400", "-vsd", "500"],
}


def rodar(audio: Path, modelo: str, extra: list[str] | None) -> Path:
    cmd = [sys.executable, str(AQUI / "transcrever.py"), str(audio), "--modelo", modelo, "--threads", "12",
           "--prioridade-normal", "--reusar"]
    if extra is not None:
        cmd.append("--vad")
        if extra:
            cmd += ["--extra", *extra]
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    linha = [l for l in r.stdout.splitlines() if l.startswith("Saída: ")]
    if r.returncode != 0 or not linha:
        raise RuntimeError(r.stdout[-500:] + r.stderr[-500:])
    return Path(linha[-1][7:])


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser()
    ap.add_argument("--modelo", default="large-v3-turbo-q5_0")
    ap.add_argument("--audios", nargs="+", default=["minas_gerais", "recife"])
    a = ap.parse_args()

    print(f"Modelo: {a.modelo}\n{'config':22} " + " ".join(f"{s[:14]:>15}" for s in a.audios) + f" {'média':>8} {'inventadas':>11}")
    resultados = {}
    for nome, extra in CONFIGS.items():
        wers = []
        for s in a.audios:
            txt = rodar(CORAA / f"coraa_{s}.wav", a.modelo, extra)
            ref = normalizar((CORAA / f"coraa_{s}.gabarito.txt").read_text(encoding="utf-8"), True, True)
            wers.append(jiwer.wer(ref, normalizar(txt.read_text(encoding="utf-8"), True, True)))
        # alucinação: palavras inseridas no teste de silêncio/ruído
        txt = rodar(ALUC / "teste_alucinacao.wav", a.modelo, extra)
        ref = normalizar((ALUC / "teste_alucinacao.gabarito.txt").read_text(encoding="utf-8-sig"))
        ins = jiwer.process_words(ref, normalizar(txt.read_text(encoding="utf-8"))).insertions
        media = sum(wers) / len(wers)
        resultados[nome] = {"wer": wers, "media": media, "inventadas": ins}
        print(f"{nome:22} " + " ".join(f"{w:15.2%}" for w in wers) + f" {media:8.2%} {ins:11}", flush=True)
    out = Path(r"D:\TranscritorDev\bench\relatorios") / f"vad_{a.modelo}.json"
    out.write_text(json.dumps(resultados, ensure_ascii=False, indent=1), encoding="utf-8")
    print(f"\n→ {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
