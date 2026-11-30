"""Pós-processamento: JSON completo do whisper-cli (-ojf) → TXT final.

Faz SOMENTE operações verificáveis e registradas (nada é reescrito por modelo generativo):
  1. Remove frases-fantasma conhecidas (créditos de legenda etc.) quando são o segmento INTEIRO.
  2. Remove repetições em loop (mesmo segmento ≥ N vezes seguidas; n-gramas repetidos dentro do segmento).
  3. Marca palavras de baixa confiança como [palavra?].
  4. Agrupa em parágrafos (pausa longa ou parágrafo muito longo) com [hh:mm:ss] no início.
Tudo que é removido vai para *_removidos.txt com o timestamp, para auditoria.

Uso:
  python pos_processar.py saida.json [--limiar 0.40] [--pausa 2.0]
"""
from __future__ import annotations

import argparse
import json
import re
import sys
import unicodedata
from dataclasses import dataclass
from pathlib import Path

# Frases-fantasma típicas do Whisper em PT (vêm de legendas nos dados de treino).
# Só são removidas quando ocupam o segmento inteiro.
FANTASMAS = [
    r"legenda(s|do|da)? (por|pela|de)\b.*",
    r".*amara\.org.*",
    r"legendas? pela comunidade.*",
    r"(transcri[çc][ãa]o|tradu[çc][ãa]o|revis[ãa]o) (e|por|de)\b.*(legenda|amara).*",
    r"inscreva-se no canal.*",
    r"(obrigad[oa] )?por assistir[.!]*",
    r"subt[íi]tulos? (por|realizados).*",
]
FANTASMAS_RE = [re.compile(rf"^\s*{p}\s*$", re.IGNORECASE) for p in FANTASMAS]
MAX_PALAVRAS_POR_S = 8.0


@dataclass
class Palavra:
    texto: str
    ini_ms: int
    fim_ms: int
    prob: float


@dataclass
class Segmento:
    ini_ms: int
    fim_ms: int
    palavras: list[Palavra]

    @property
    def texto(self) -> str:
        return "".join(p.texto for p in self.palavras).strip()


def norm(t: str) -> str:
    t = unicodedata.normalize("NFC", t).lower()
    return re.sub(r"\s+", " ", re.sub(r"[^\w\s]", " ", t)).strip()


def ler_segmentos(json_path: Path) -> list[Segmento]:
    d = json.loads(json_path.read_text(encoding="utf-8"))
    segs = []
    for s in d["transcription"]:
        palavras: list[Palavra] = []
        for tk in s.get("tokens", []):
            txt = tk["text"]
            if txt.startswith("[_") or not txt:
                continue
            ini, fim, p = tk["offsets"]["from"], tk["offsets"]["to"], float(tk["p"])
            pontuacao = not re.search(r"\w", txt)
            if palavras and (not txt.startswith(" ") or pontuacao):
                # continuação da palavra (sub-token) ou pontuação colada
                w = palavras[-1]
                w.texto += txt
                w.fim_ms = fim
                if not pontuacao:
                    w.prob = min(w.prob, p)
            else:
                palavras.append(Palavra(txt, ini, fim, 1.0 if pontuacao else p))
        if palavras:
            segs.append(Segmento(s["offsets"]["from"], s["offsets"]["to"], palavras))
    return segs


def ts(ms: int) -> str:
    s = ms // 1000
    return f"{s // 3600:02d}:{s % 3600 // 60:02d}:{s % 60:02d}"


def filtrar(segs: list[Segmento], max_rep: int) -> tuple[list[Segmento], list[str]]:
    mantidos, removidos = [], []
    ultimo, rep = None, 0
    for s in segs:
        t = s.texto
        # densidade impossível: fala humana fica em ~2–4 palavras/s; > 8 palavras/s = texto gerado sem áudio
        n_pal = len(norm(t).split())
        dur_s = max((s.fim_ms - s.ini_ms) / 1000, 0.1)
        if n_pal >= 4 and n_pal / dur_s > MAX_PALAVRAS_POR_S:
            removidos.append(f"[{ts(s.ini_ms)}] DENSIDADE ({n_pal} palavras em {dur_s:.1f} s): {t}")
            continue
        if any(r.match(t) for r in FANTASMAS_RE):
            removidos.append(f"[{ts(s.ini_ms)}] FANTASMA: {t}")
            continue
        n = norm(t)
        rep = rep + 1 if n and n == ultimo else 1
        ultimo = n
        # frase longa (≥5 palavras) idêntica em sequência quase nunca é fala real: tolera só 1 cópia
        limite = 1 if len(n.split()) >= 5 else max_rep
        if rep > limite:
            removidos.append(f"[{ts(s.ini_ms)}] REPETIÇÃO #{rep}: {t}")
            continue
        # loop interno: mesmo n-grama (3–8 palavras) repetido 4+ vezes seguidas no segmento
        ws = s.palavras
        for k in range(3, 9):
            i = 0
            while i + k * 4 <= len(ws):
                bloco = [norm(w.texto) for w in ws[i:i + k]]
                j = i + k
                while j + k <= len(ws) and [norm(w.texto) for w in ws[j:j + k]] == bloco:
                    j += k
                if (j - i) // k >= 4:
                    cortado = "".join(w.texto for w in ws[i + k:j]).strip()
                    removidos.append(f"[{ts(ws[i].ini_ms)}] LOOP ({(j - i) // k}× '{' '.join(bloco)}'): {cortado}")
                    ws = ws[:i + k] + ws[j:]
                i += 1
        s.palavras = ws
        mantidos.append(s)
    return mantidos, removidos


def renderizar(segs: list[Segmento], limiar: float, pausa_s: float, max_par_s: float) -> str:
    paragrafos: list[str] = []
    atual: list[str] = []
    ini_par = fim_ant = None
    for s in segs:
        nova = (
            ini_par is None
            or (s.ini_ms - fim_ant) / 1000 >= pausa_s
            or ((s.ini_ms - ini_par) / 1000 >= max_par_s and atual and re.search(r"[.!?]$", atual[-1]))
            # modelos que pontuam pouco (Large-v3): força quebra em 1,5× o máximo, na fronteira do segmento
            or ((s.ini_ms - ini_par) / 1000 >= max_par_s * 1.5 and atual)
        )
        if nova and atual:
            paragrafos.append(f"[{ts(ini_par)}] " + " ".join(atual))
            atual = []
        if nova:
            ini_par = s.ini_ms
        palavras = []
        for w in s.palavras:
            t = w.texto.strip()
            if w.prob < limiar and re.search(r"\w", t):
                m = re.match(r"^(.*?\w)(\W*)$", t)  # mantém pontuação fora do colchete
                t = f"[{m.group(1)}?]{m.group(2)}" if m else f"[{t}?]"
            palavras.append(t)
        atual.append(" ".join(palavras))
        fim_ant = s.fim_ms
    if atual:
        paragrafos.append(f"[{ts(ini_par)}] " + " ".join(atual))
    return "\n\n".join(paragrafos) + "\n"


def grafia_glossario(segs: list[Segmento], glossario: list[str]) -> list[str]:
    """Troca a GRAFIA de uma palavra (ou par de palavras) pela do glossário somente quando a chave
    fonética é IDÊNTICA e tem ≥ 5 caracteres (ex.: 'Tainara' → 'Thaynara'). Nada é trocado por
    semelhança parcial. Cada troca é registrada."""
    from selecionar_termos import chave_fonetica

    mapa = {}
    for t in glossario:
        k = chave_fonetica(t)
        if len(k) >= 5:
            mapa.setdefault(k, t)
    log = []
    for s in segs:
        ws = s.palavras
        i = 0
        while i < len(ws):
            for n in (2, 1):  # tenta pares primeiro ("Power BI", "E Social")
                if i + n > len(ws):
                    continue
                bruto = "".join(w.texto for w in ws[i:i + n]).strip()
                m = re.match(r"^(.*?)([.,;:!?]*)$", bruto)
                nucleo, pont = m.group(1), m.group(2)
                alvo = mapa.get(chave_fonetica(nucleo))
                if alvo and nucleo != alvo:
                    log.append(f"[{ts(ws[i].ini_ms)}] GRAFIA: '{nucleo}' → '{alvo}'")
                    novo = Palavra(" " + alvo + pont, ws[i].ini_ms, ws[i + n - 1].fim_ms, min(w.prob for w in ws[i:i + n]))
                    ws[i:i + n] = [novo]
                    break
            i += 1
    return log


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.path.insert(0, str(Path(__file__).parent))
    ap = argparse.ArgumentParser()
    ap.add_argument("--glossario", type=Path, help="aplica grafia do glossário (só casamento fonético exato)")
    ap.add_argument("json", type=Path)
    ap.add_argument("--limiar", type=float, default=0.40, help="probabilidade abaixo da qual a palavra vira [palavra?]")
    ap.add_argument("--pausa", type=float, default=2.0, help="pausa (s) que abre novo parágrafo")
    ap.add_argument("--max-paragrafo", type=float, default=60.0, help="duração máx. (s) antes de quebrar no fim de frase")
    ap.add_argument("--max-repeticoes", type=int, default=2)
    a = ap.parse_args()

    segs = ler_segmentos(a.json)
    segs, removidos = filtrar(segs, a.max_repeticoes)
    if a.glossario:
        gl = [l.strip() for l in a.glossario.read_text(encoding="utf-8-sig").splitlines() if l.strip() and not l.startswith("#")]
        removidos += grafia_glossario(segs, gl)
    texto = renderizar(segs, a.limiar, a.pausa, a.max_paragrafo)
    base = a.json.with_suffix("")
    Path(f"{base}_final.txt").write_text(texto, encoding="utf-8")
    Path(f"{base}_removidos.txt").write_text("\n".join(removidos) + ("\n" if removidos else ""), encoding="utf-8")
    marcadas = texto.count("?]")
    print(f"{len(segs)} segmentos | {len(removidos)} removidos | {marcadas} palavras marcadas [?]")
    print(f"Saída: {base}_final.txt")
    return 0


if __name__ == "__main__":
    sys.exit(main())
