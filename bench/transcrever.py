"""PoC: arquivo de áudio/vídeo -> WAV 16 kHz mono -> whisper.cpp -> TXT + métricas.

Ferramenta de DESENVOLVIMENTO (o usuário final não usa Python).
Uso:
  python transcrever.py ARQUIVO --modelo large-v3-turbo-q5_0 [--vad] [--threads 6] [--prompt-arquivo glossario.txt]

Tudo que é gerado vai para D:\\TranscritorDev\\bench\\runs (nunca no C:).
O arquivo original nunca é modificado: o ffmpeg só lê e grava um WAV novo.
"""
from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import hashlib
import json
import os
import platform
import re
import subprocess
import sys
import time
from pathlib import Path

BASE = Path(r"D:\TranscritorDev")
WHISPER_CLI = BASE / "tools" / "whisper" / "Release" / "whisper-cli.exe"
FFMPEG = next((BASE / "tools" / "ffmpeg").glob("*/bin/ffmpeg.exe"), None)
MODELS = BASE / "models"
VAD_MODEL = MODELS / "ggml-silero-v6.2.0.bin"
RUNS = BASE / "bench" / "runs"


# ---------- medição de recursos do processo filho (Windows, sem dependências) ----------
class PROCESS_MEMORY_COUNTERS(ctypes.Structure):
    _fields_ = [
        ("cb", wt.DWORD), ("PageFaultCount", wt.DWORD),
        ("PeakWorkingSetSize", ctypes.c_size_t), ("WorkingSetSize", ctypes.c_size_t),
        ("QuotaPeakPagedPoolUsage", ctypes.c_size_t), ("QuotaPagedPoolUsage", ctypes.c_size_t),
        ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t), ("QuotaNonPagedPoolUsage", ctypes.c_size_t),
        ("PagefileUsage", ctypes.c_size_t), ("PeakPagefileUsage", ctypes.c_size_t),
    ]


def _proc_stats(handle: int) -> dict:
    pmc = PROCESS_MEMORY_COUNTERS()
    pmc.cb = ctypes.sizeof(pmc)
    ctypes.WinDLL("psapi").GetProcessMemoryInfo(wt.HANDLE(handle), ctypes.byref(pmc), pmc.cb)
    c, e, k, u = (wt.FILETIME() for _ in range(4))
    ctypes.windll.kernel32.GetProcessTimes(wt.HANDLE(handle), *(ctypes.byref(x) for x in (c, e, k, u)))
    ft = lambda f: ((f.dwHighDateTime << 32) | f.dwLowDateTime) / 1e7  # noqa: E731
    return {
        "pico_ram_mb": round(pmc.PeakWorkingSetSize / 2**20, 1),
        "pico_commit_mb": round(pmc.PeakPagefileUsage / 2**20, 1),
        "cpu_user_s": round(ft(u), 1),
        "cpu_kernel_s": round(ft(k), 1),
    }


BELOW_NORMAL_PRIORITY_CLASS = 0x00004000


def run_measured(cmd: list[str], log_path: Path, low_priority: bool) -> dict:
    flags = BELOW_NORMAL_PRIORITY_CLASS if low_priority else 0
    t0 = time.perf_counter()
    with open(log_path, "w", encoding="utf-8", errors="replace") as log:
        p = subprocess.Popen(cmd, stdout=log, stderr=subprocess.STDOUT, creationflags=flags)
        p.wait()
        stats = _proc_stats(int(p._handle))  # handle continua válido até o objeto ser coletado
    stats["tempo_s"] = round(time.perf_counter() - t0, 1)
    stats["codigo_saida"] = p.returncode
    return stats


# ---------- etapas ----------
def preparar_audio(origem: Path, destino_dir: Path) -> tuple[Path, float]:
    """Extrai/converte para WAV PCM 16 kHz mono. Mistura canais (downmix) — análise por canal fica para depois."""
    wav = destino_dir / "audio_16k.wav"
    if not wav.exists():
        cmd = [str(FFMPEG), "-hide_banner", "-nostdin", "-y", "-i", str(origem),
               "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", str(wav)]
        r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
        if r.returncode != 0:
            raise RuntimeError(f"ffmpeg falhou:\n{r.stderr[-2000:]}")
    duracao = (wav.stat().st_size - 44) / (16000 * 2)
    return wav, duracao


def montar_prompt(caminho: Path | None) -> str | None:
    if not caminho:
        return None
    termos = [t.strip() for t in caminho.read_text(encoding="utf-8-sig").splitlines() if t.strip() and not t.startswith("#")]
    return ", ".join(termos)


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser()
    ap.add_argument("arquivo", type=Path)
    ap.add_argument("--modelo", default="large-v3-turbo-q5_0")
    ap.add_argument("--vad", action="store_true")
    ap.add_argument("--threads", type=int, default=max(1, (os.cpu_count() or 4) // 2))
    ap.add_argument("--beam", type=int, default=5)
    ap.add_argument("--prompt-arquivo", type=Path)
    ap.add_argument("--inicio", type=float, help="recortar: início em segundos")
    ap.add_argument("--duracao", type=float, help="recortar: duração em segundos")
    ap.add_argument("--prioridade-normal", action="store_true", help="por padrão roda em prioridade BAIXA")
    ap.add_argument("--reusar", action="store_true", help="não reprocessa se já existe resultado válido")
    ap.add_argument("--extra", nargs=argparse.REMAINDER, default=[], help="args extras p/ whisper-cli")
    a = ap.parse_args()

    origem = a.arquivo.resolve()
    if not origem.is_file():
        print(f"Arquivo não encontrado: {origem}", file=sys.stderr)
        return 2
    modelo = MODELS / f"ggml-{a.modelo}.bin"
    for p, nome in ((WHISPER_CLI, "whisper-cli"), (FFMPEG, "ffmpeg"), (modelo, "modelo")):
        if not p or not Path(p).exists():
            print(f"Faltando {nome}: {p}", file=sys.stderr)
            return 2

    # pasta do áudio: identificada pelo hash parcial do arquivo (estável e sem caracteres problemáticos)
    h = hashlib.sha1(origem.name.encode("utf-8") + str(origem.stat().st_size).encode()).hexdigest()[:10]
    trecho = f"_{int(a.inicio or 0)}s+{int(a.duracao)}s" if a.duracao else ""
    audio_dir = RUNS / f"{h}{trecho}"
    audio_dir.mkdir(parents=True, exist_ok=True)
    (audio_dir / "origem.txt").write_text(str(origem), encoding="utf-8")

    # recorte opcional (para testes rápidos em trechos)
    fonte = origem
    if a.duracao:
        recorte = audio_dir / "recorte.wav"
        if not recorte.exists():
            subprocess.run([str(FFMPEG), "-hide_banner", "-nostdin", "-y", "-ss", str(a.inicio or 0), "-t", str(a.duracao),
                            "-i", str(origem), "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", str(recorte)],
                           check=True, capture_output=True)
        fonte = recorte
    wav, duracao = preparar_audio(fonte, audio_dir)

    cfg = f"{a.modelo}_t{a.threads}_b{a.beam}{'_vad' if a.vad else ''}{('_p-' + a.prompt_arquivo.stem) if a.prompt_arquivo else ''}"
    if a.extra:
        cfg += "_x" + re.sub(r"[^A-Za-z0-9.]+", "", "".join(a.extra))
    out_dir = audio_dir / cfg
    out_dir.mkdir(exist_ok=True)
    out_base = out_dir / "saida"
    if a.reusar and (out_dir / "metricas.json").exists():
        anterior = json.loads((out_dir / "metricas.json").read_text(encoding="utf-8"))
        if anterior.get("codigo_saida") == 0 and Path(f"{out_base}.txt").exists():
            print(f"[reaproveitado] {cfg}")
            print(f"Saída: {out_base}.txt")
            return 0

    cmd = [str(WHISPER_CLI), "-m", str(modelo), "-f", str(wav), "-l", "pt",
           "-t", str(a.threads), "-bs", str(a.beam), "-bo", str(a.beam),
           "-ojf", "-otxt", "-of", str(out_base), "-pp"]
    if a.vad:
        cmd += ["--vad", "-vm", str(VAD_MODEL)]
    prompt = montar_prompt(a.prompt_arquivo)
    if prompt:
        cmd += ["--prompt", prompt]
    cmd += a.extra

    print(f"Transcrevendo {duracao/60:.1f} min com {cfg} (prioridade {'normal' if a.prioridade_normal else 'baixa'})...")
    stats = run_measured(cmd, out_dir / "whisper.log", low_priority=not a.prioridade_normal)
    metricas = {
        "arquivo": str(origem), "duracao_audio_s": round(duracao, 1), "config": cfg,
        "modelo": a.modelo, "threads": a.threads, "beam": a.beam, "vad": a.vad,
        "prompt": prompt, "comando": cmd, **stats,
        "fator_tempo_real": round(stats["tempo_s"] / duracao, 2) if duracao else None,
        "hardware": {"cpu": platform.processor(), "nucleos_logicos": os.cpu_count()},
        "data": time.strftime("%Y-%m-%d %H:%M:%S"),
    }
    (out_dir / "metricas.json").write_text(json.dumps(metricas, ensure_ascii=False, indent=2), encoding="utf-8")
    if stats["codigo_saida"] != 0:
        print(f"ERRO: whisper-cli saiu com código {stats['codigo_saida']}. Veja {out_dir / 'whisper.log'}", file=sys.stderr)
        return 1
    print(json.dumps({k: metricas[k] for k in ("tempo_s", "fator_tempo_real", "pico_ram_mb", "cpu_user_s")}, ensure_ascii=False))
    print(f"Saída: {out_base}.txt")
    return 0


if __name__ == "__main__":
    sys.exit(main())
