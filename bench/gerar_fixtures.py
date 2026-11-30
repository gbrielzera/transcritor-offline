"""Gera fixtures de PARIDADE Python → C# (tests/Transcritor.Core.Tests/Fixtures).
Só conteúdo sintético (voz TTS / JSON montado aqui) — nada de vídeos do usuário nem do CORAA.

Uso: python bench/gerar_fixtures.py
"""
from __future__ import annotations

import json
import shutil
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import pos_processar as pp  # noqa: E402
from selecionar_termos import chave_fonetica, palavras_ouvidas, selecionar  # noqa: E402

RAIZ = Path(__file__).resolve().parent.parent
FIX = RAIZ / "tests" / "Transcritor.Core.Tests" / "Fixtures"
RUNS = Path(r"D:\TranscritorDev\bench\runs")
AMOSTRAS = Path(r"D:\TranscritorDev\amostras")


def achar_run(nome_audio: str, cfg: str) -> Path:
    for d in RUNS.iterdir():
        o = d / "origem.txt"
        if o.exists() and o.read_text(encoding="utf-8").endswith(nome_audio) and (d / cfg / "saida.json").exists():
            return d / cfg / "saida.json"
    raise FileNotFoundError(f"{nome_audio} / {cfg}")


def json_sintetico_densidade() -> dict:
    """Segmentos normais + segmentos 'sem áudio' (0,1 s com muitas palavras), como o Large-v3 gerou."""
    def seg(ini, fim, texto, p=0.9):
        palavras = texto.split(" ")
        passo = max(1, (fim - ini) // max(1, len(palavras)))
        toks = [{"text": "[_BEG_]", "offsets": {"from": ini, "to": ini}, "p": 1.0}]
        for i, w in enumerate(palavras):
            toks.append({"text": " " + w, "offsets": {"from": ini + i * passo, "to": ini + (i + 1) * passo}, "p": p})
        return {"offsets": {"from": ini, "to": fim}, "text": " " + texto, "tokens": toks}
    return {"transcription": [
        seg(0, 4000, "hoje vamos ver só o resumo e um quadro aqui,"),
        seg(4000, 8000, "só pra ficar claro, aqui está o calendário da equipe,"),
        seg(8000, 8100, "aqui está o calendário da equipe, e aqui nessa planilha de prazos tem as datas"),
        seg(8100, 12000, "e aqui nessa planilha de prazos tem as datas que a gente combinou."),
        seg(15000, 15500, "aqui a gente confirma o horário reunião, sala, andar, bloco"),
        seg(15500, 19000, "aqui a gente confirma o horário da reunião.", p=0.3),
        seg(19000, 21000, "Legendas pela comunidade Amara.org"),
        seg(21000, 24000, "Encerra a reunião e é isso."),
        seg(24000, 27000, "Encerra a reunião e é isso."),
    ]}


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    FIX.mkdir(parents=True, exist_ok=True)

    # 1) chaves fonéticas
    gl = [l.strip() for l in (AMOSTRAS / "glossario" / "glossario_completo.txt").read_text(encoding="utf-8-sig").splitlines() if l.strip()]
    extras = ["Tainara", "Cleberson", "E-Social", "O Ellington", "Supravisio", "CIGEP", "Cefaz", "Graziele", "Cicredi",
              "Datasol", "PEG e", "ação", "Açúcar", "chave", "Queijo", "guerra", "Philipe", "hoje", "Hélio", "xícara",
              "Wellington", "Yasmin", "sessão", "exceção", "nh lh", "água", "  espaços  ", "R$ 2.300", "Dois-três"]
    (FIX / "fonetica.json").write_text(json.dumps({w: chave_fonetica(w) for w in gl + extras}, ensure_ascii=False, indent=1), encoding="utf-8")

    # 2) seleção de termos (glossário com distratores × 1ª passada do áudio TTS)
    j_nomes = achar_run("nomes.wav", "large-v3-turbo-q5_0_t12_b5_vad")
    shutil.copy(j_nomes, FIX / "nomes_turbo.json")
    shutil.copy(AMOSTRAS / "glossario" / "glossario_completo.txt", FIX / "glossario_completo.txt")
    texto = " ".join(s["text"] for s in json.loads(j_nomes.read_text(encoding="utf-8"))["transcription"])
    sel = selecionar(palavras_ouvidas(j_nomes), gl, 0.72, 25)
    (FIX / "nomes_turbo.selecao.json").write_text(json.dumps([[t, r] for t, r, _ in sel], ensure_ascii=False, indent=1), encoding="utf-8")

    # 3) pós-processador: (a) alucinação sem VAD, (b) nomes com grafia, (c) densidade sintética
    casos = {
        "alucinacao_semvad": (achar_run("teste_alucinacao.wav", "large-v3-turbo-q5_0_t6_b5"), None),
        "nomes_turbo": (j_nomes, gl),
    }
    (FIX / "densidade_sintetico.json").write_text(json.dumps(json_sintetico_densidade(), ensure_ascii=False, indent=1), encoding="utf-8")
    casos["densidade_sintetico"] = (FIX / "densidade_sintetico.json", None)

    for nome, (jp, glossario) in casos.items():
        if jp.parent != FIX:
            shutil.copy(jp, FIX / f"{nome}.json")
        segs = pp.ler_segmentos(FIX / f"{nome}.json")
        segs, reg = pp.filtrar(segs, 2)
        if glossario:
            reg += pp.grafia_glossario(segs, glossario)
        txt = pp.renderizar(segs, 0.40, 2.0, 60.0)
        (FIX / f"{nome}.esperado.txt").write_text(txt, encoding="utf-8")
        (FIX / f"{nome}.registro.txt").write_text("\n".join(reg) + ("\n" if reg else ""), encoding="utf-8")
        print(f"{nome}: {len(reg)} registros, {txt.count('?]')} marcadas")
    print(f"Fixtures em {FIX}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
