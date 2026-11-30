"""Baixa SOMENTE alguns trechos do CORAA (dev.zip, 1,2 GB) via leitura parcial HTTP (Range),
sem baixar o zip inteiro. Monta arquivos longos (~N min) por sotaque, com 1 s de silêncio
entre trechos, e o gabarito correspondente — simulando uma gravação contínua.

Licença do CORAA: CC BY-NC-ND 4.0 (uso pessoal/não comercial, sem redistribuição de derivados).
Os arquivos ficam só em D:\\TranscritorDev\\coraa e não são distribuídos com o app.
"""
from __future__ import annotations

import csv
import io
import json
import random
import subprocess
import sys
import urllib.request
import wave
import zipfile
from pathlib import Path

URL = "https://huggingface.co/datasets/gabrielrstan/CORAA-v1.1/resolve/main/dev.zip"
BASE = Path(r"D:\TranscritorDev\coraa")
MINUTOS_POR_SOTAQUE = 4.0
FFMPEG = next(Path(r"D:\TranscritorDev\tools\ffmpeg").glob("*/bin/ffmpeg.exe"))


class HttpArquivo(io.RawIOBase):
    """Arquivo somente-leitura e 'seekable' sobre HTTP Range (suficiente para zipfile)."""

    def __init__(self, url: str):
        req = urllib.request.Request(url, method="HEAD")
        with urllib.request.urlopen(req) as r:
            self.url = r.geturl()  # segue redirecionamento p/ CDN
            self.tamanho = int(r.headers["Content-Length"])
        self.pos = 0
        self.baixado = 0

    def seekable(self):
        return True

    def readable(self):
        return True

    def tell(self):
        return self.pos

    def seek(self, off, whence=0):
        self.pos = {0: off, 1: self.pos + off, 2: self.tamanho + off}[whence]
        return self.pos

    def readinto(self, b):
        if self.pos >= self.tamanho:
            return 0
        fim = min(self.pos + len(b), self.tamanho) - 1
        req = urllib.request.Request(self.url, headers={"Range": f"bytes={self.pos}-{fim}"})
        for tentativa in range(4):
            try:
                with urllib.request.urlopen(req, timeout=60) as r:
                    dados = r.read()
                break
            except Exception:
                if tentativa == 3:
                    raise
        n = len(dados)
        b[:n] = dados
        self.pos += n
        self.baixado += n
        return n


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    meta = list(csv.DictReader(open(BASE / "metadata_dev_final.csv", encoding="utf-8")))
    # só PT-BR, anotação sem votos negativos, texto com pelo menos 3 palavras
    meta = [m for m in meta if m["variety"] == "pt_br" and m["down_votes"] == "0" and len(m["text"].split()) >= 3]
    por_sotaque: dict[str, list[dict]] = {}
    for m in meta:
        por_sotaque.setdefault(m["accent"], []).append(m)

    f = HttpArquivo(URL)
    z = zipfile.ZipFile(io.BufferedReader(f, buffer_size=1 << 20))
    nomes = {n.replace("\\", "/").split("/", 1)[-1] if n.count("/") > 2 else n: n for n in z.namelist()}
    print(f"zip remoto: {f.tamanho/2**20:.0f} MiB, {len(nomes)} entradas; índice lido com {f.baixado/2**20:.1f} MiB")

    random.seed(42)  # amostra reprodutível
    resumo = {}
    for sotaque, itens in sorted(por_sotaque.items()):
        random.shuffle(itens)
        slug = "".join(c if c.isalnum() else "_" for c in sotaque.lower()).strip("_")
        saida_wav, saida_txt = BASE / f"coraa_{slug}.wav", BASE / f"coraa_{slug}.gabarito.txt"
        quadros, textos, dur, usados = [], [], 0.0, []
        silencio = b"\x00\x00" * 16000
        for m in itens:
            if dur >= MINUTOS_POR_SOTAQUE * 60:
                break
            chave = m["file_path"]
            nome_zip = nomes.get(chave) or next((v for k, v in nomes.items() if k.endswith(chave.split("/", 1)[-1])), None)
            if not nome_zip:
                continue
            # CORAA usa WAV float32; o ffmpeg converte para PCM 16-bit 16 kHz mono
            r = subprocess.run([str(FFMPEG), "-hide_banner", "-loglevel", "error", "-i", "pipe:0",
                                "-f", "s16le", "-ac", "1", "-ar", "16000", "pipe:1"],
                               input=z.read(nome_zip), capture_output=True)
            if r.returncode != 0 or not r.stdout:
                continue
            pcm = r.stdout
            quadros += [pcm, silencio]
            textos.append(m["text"].strip())
            dur += len(pcm) / 32000 + 1
            usados.append({"arquivo": chave, "dataset": m["dataset"], "estilo": m["speech_style"], "texto": m["text"]})
        with wave.open(str(saida_wav), "wb") as w:
            w.setnchannels(1)
            w.setsampwidth(2)
            w.setframerate(16000)
            w.writeframes(b"".join(quadros))
        saida_txt.write_text(" ".join(textos) + "\n", encoding="utf-8")
        (BASE / f"coraa_{slug}.trechos.json").write_text(json.dumps(usados, ensure_ascii=False, indent=1), encoding="utf-8")
        resumo[sotaque] = (len(usados), round(dur / 60, 1))
        print(f"{sotaque:20} {len(usados):4} trechos  {dur/60:4.1f} min  → {saida_wav.name}  (baixado até agora: {f.baixado/2**20:.0f} MiB)")
    print(f"Total baixado: {f.baixado/2**20:.0f} MiB de {f.tamanho/2**20:.0f} MiB")
    return 0


if __name__ == "__main__":
    sys.exit(main())
