"""Monta o pacote portátil em D:\\TranscritorDev\\pacote\\Transcritor (depois do `dotnet publish`) e gera o .zip.

Uso:
  1. source tools/dev-env.sh
  2. dotnet publish src/Transcritor.App -c Release -r win-x64 --self-contained true \\
       -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o 'D:\\TranscritorDev\\pacote\\Transcritor'
  3. python tools/montar_pacote.py [--sem-zip]
"""
from __future__ import annotations

import argparse
import hashlib
import shutil
import sys
import zipfile
from pathlib import Path

RAIZ = Path(__file__).resolve().parent.parent
DEV = Path(r"D:\TranscritorDev")
PACOTE = DEV / "pacote" / "Transcritor"
MODELOS = ["ggml-large-v3-turbo-q5_0.bin", "ggml-large-v3-q5_0.bin", "ggml-silero-v6.2.0.bin"]
# Runtime do Visual C++ exigido pelo whisper.cpp (ver tools/dependencias.py); implantado junto do executável,
# porque o PC alvo não permite instalar o redistribuível.
VC_RUNTIME = ["vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "vcomp140.dll"]

GLOSSARIO = """# Um termo por linha: nomes de pessoas, siglas, sistemas, termos da área.
# Linhas começando com # são ignoradas. Troque os exemplos pelos seus.
Thaynara
Kleberson
eSocial
SEFAZ
Power BI
CNAB
"""


def copiar(origem: Path, destino: Path) -> None:
    destino.parent.mkdir(parents=True, exist_ok=True)
    if not destino.exists() or destino.stat().st_size != origem.stat().st_size:
        shutil.copy2(origem, destino)


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser()
    ap.add_argument("--sem-zip", action="store_true")
    a = ap.parse_args()
    if not (PACOTE / "Transcritor.exe").exists():
        print("Rode o dotnet publish primeiro.", file=sys.stderr)
        return 2
    if (PACOTE / "caminhos.json").exists():
        print("ERRO: caminhos.json (de desenvolvimento) não pode ir no pacote.", file=sys.stderr)
        return 2

    # remove restos de execuções de teste (nunca vão no pacote)
    for pasta in ("gravacoes", "trabalho"):
        shutil.rmtree(PACOTE / pasta, ignore_errors=True)
    for padrao in ("configuracoes.json", "erros.log", "diagnostico/resultado_teste.txt", "diagnostico/saida_*",
                   "diagnostico/whisper_*.txt", "diagnostico/teste_mic.wav"):
        for f in PACOTE.glob(padrao):
            f.unlink()

    whisper = DEV / "tools" / "whisper" / "Release"
    for f in [whisper / "whisper-cli.exe", whisper / "whisper.dll", *whisper.glob("ggml*.dll")]:
        copiar(f, PACOTE / "motor" / "whisper" / f.name)
    for dll in VC_RUNTIME:
        copiar(Path(r"C:\Windows\System32") / dll, PACOTE / "motor" / "whisper" / dll)

    ff = next((DEV / "tools" / "ffmpeg").glob("*/bin")).parent
    for f in (ff / "bin").iterdir():
        if f.name == "ffmpeg.exe" or f.suffix.lower() == ".dll":
            copiar(f, PACOTE / "motor" / "ffmpeg" / f.name)

    for m in MODELOS:
        copiar(DEV / "models" / m, PACOTE / "modelos" / m)

    lic = PACOTE / "licencas"
    fontes = DEV / "downloads" / "licencas"
    for origem, nome in [
        (fontes / "ggml-org_whisper.cpp.txt", "whisper.cpp (MIT).txt"),
        (fontes / "openai_whisper.txt", "Modelos Whisper - OpenAI (MIT).txt"),
        (fontes / "snakers4_silero-vad.txt", "Silero VAD (MIT).txt"),
        (fontes / "naudio_NAudio.txt", "NAudio (MIT).txt"),
        (DEV / "dotnet" / "LICENSE.txt", ".NET (MIT).txt"),
        (DEV / "dotnet" / "ThirdPartyNotices.txt", ".NET - avisos de terceiros.txt"),
        (ff / "LICENSE.txt", "FFmpeg (LGPL).txt"),
    ]:
        copiar(origem, lic / nome)
    (lic / "FFmpeg - origem e codigo-fonte.txt").write_text(
        "O FFmpeg incluído em motor\\ffmpeg é usado como programa separado, sem modificações.\n"
        f"Compilação LGPL (shared): {ff.name}, de https://github.com/BtbN/FFmpeg-Builds\n"
        "Código-fonte: https://ffmpeg.org/download.html e o repositório de compilação acima.\n"
        "As DLLs podem ser substituídas por outra compilação compatível.\n", encoding="utf-8-sig")
    (lic / "Microsoft Visual C++ Runtime.txt").write_text(
        "vcruntime140.dll, vcruntime140_1.dll, msvcp140.dll e vcomp140.dll: componentes redistribuíveis do\n"
        "Microsoft Visual C++, (c) Microsoft Corporation, sujeitos aos termos da Microsoft.\n", encoding="utf-8-sig")

    (PACOTE / "glossario-exemplo.txt").write_text(GLOSSARIO, encoding="utf-8-sig")
    for origem, destino in [(RAIZ / "kit" / "LEIA-ME.txt", PACOTE / "LEIA-ME.txt"),
                            (RAIZ / "kit" / "TESTAR.bat", PACOTE / "diagnostico" / "TESTAR.bat")]:
        destino.parent.mkdir(parents=True, exist_ok=True)
        texto = origem.read_text(encoding="utf-8").replace("\r\n", "\n").replace("\n", "\r\n")
        bom = b"\xef\xbb\xbf" if destino.suffix == ".txt" else b""   # .bat com BOM quebraria a 1ª linha
        destino.write_bytes(bom + texto.encode("utf-8"))
    copiar(DEV / "amostras" / "fala_3min.wav", PACOTE / "diagnostico" / "amostra_fala_2m49s.wav")   # voz sintética

    arquivos = sorted(p for p in PACOTE.rglob("*") if p.is_file())
    total = sum(p.stat().st_size for p in arquivos)
    print(f"Pacote: {PACOTE}  ({len(arquivos)} arquivos, {total/2**30:.2f} GB)")

    if a.sem_zip:
        return 0
    zip_path = DEV / "pacote" / "Transcritor-portatil.zip"
    with zipfile.ZipFile(zip_path, "w", allowZip64=True) as z:
        for p in arquivos:
            comp = zipfile.ZIP_STORED if p.suffix == ".bin" else zipfile.ZIP_DEFLATED   # modelos quase não comprimem
            z.write(p, Path("Transcritor") / p.relative_to(PACOTE), compress_type=comp)
    with zipfile.ZipFile(zip_path) as z:
        ruim = z.testzip()
    h = hashlib.sha256()
    with open(zip_path, "rb") as f:
        for b in iter(lambda: f.read(8 * 2**20), b""):
            h.update(b)
    print(f"Zip: {zip_path}  ({zip_path.stat().st_size/2**30:.2f} GB)  integridade: {'OK' if ruim is None else 'FALHA em ' + ruim}")
    print(f"SHA-256: {h.hexdigest()}")
    return 0 if ruim is None else 1


if __name__ == "__main__":
    sys.exit(main())
