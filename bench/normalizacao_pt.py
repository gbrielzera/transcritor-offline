"""Normalização para comparar transcrições com convenções diferentes (ex.: CORAA × Whisper).

Aplicada IGUALMENTE ao gabarito e à hipótese, só na avaliação (nunca no texto entregue ao usuário):
- números em algarismos → por extenso ("90%" → "noventa por cento", "R$ 2.300" → "dois mil e trezentos reais")
- remove hesitações/pausas preenchidas ("eh", "ah", "hum"...), que o CORAA transcreve e o Whisper omite
"""
from __future__ import annotations

import re

UNID = ["zero", "um", "dois", "três", "quatro", "cinco", "seis", "sete", "oito", "nove", "dez",
        "onze", "doze", "treze", "quatorze", "quinze", "dezesseis", "dezessete", "dezoito", "dezenove"]
DEZ = ["", "", "vinte", "trinta", "quarenta", "cinquenta", "sessenta", "setenta", "oitenta", "noventa"]
CEM = ["", "cento", "duzentos", "trezentos", "quatrocentos", "quinhentos", "seiscentos",
       "setecentos", "oitocentos", "novecentos"]

HESITACOES = {"eh", "ah", "ahn", "ãh", "hã", "ã", "hum", "hmm", "hm", "uhm", "uh", "uhn", "mhm", "éh", "ehm", "ahm"}


def _ate_mil(n: int) -> str:
    if n < 20:
        return UNID[n]
    if n < 100:
        d, u = divmod(n, 10)
        return DEZ[d] + (f" e {UNID[u]}" if u else "")
    if n == 100:
        return "cem"
    c, r = divmod(n, 100)
    return CEM[c] + (f" e {_ate_mil(r)}" if r else "")


def extenso(n: int) -> str:
    if n < 1000:
        return _ate_mil(n)
    grupos = []  # (valor do grupo 0-999, texto)
    for valor, sing, plur in ((10**9, "bilhão", "bilhões"), (10**6, "milhão", "milhões"), (1000, "mil", "mil"), (1, "", "")):
        q, n = divmod(n, valor)
        if q:
            if valor == 1000:
                txt = "mil" if q == 1 else f"{_ate_mil(q)} mil"
            elif valor == 1:
                txt = _ate_mil(q)
            else:
                txt = f"{_ate_mil(q)} {sing if q == 1 else plur}"
            grupos.append((q, txt))
    saida = grupos[0][1]
    for i, (q, txt) in enumerate(grupos[1:], 1):
        ultimo = i == len(grupos) - 1
        # "e" antes do último grupo quando ele é < 100 ou centena redonda: "dois milhões e trezentos mil"
        saida += (" e " if ultimo and (q < 100 or q % 100 == 0) else " ") + txt
    return saida


def _num(token: str) -> str:
    """'2.300' → 2300; '2,5' → 'dois vírgula cinco'."""
    if re.fullmatch(r"\d{1,3}(\.\d{3})+", token):
        return extenso(int(token.replace(".", "")))
    if re.fullmatch(r"\d+,\d+", token):
        i, d = token.split(",")
        return f"{extenso(int(i))} vírgula {' '.join(UNID[int(c)] for c in d) if d.startswith('0') else extenso(int(d))}"
    return extenso(int(token))


def para_extenso(t: str) -> str:
    t = re.sub(r"R\$\s*([\d.,]+)", lambda m: f"{m.group(1)} reais", t)
    t = re.sub(r"(\d[\d.,]*)\s*%", lambda m: f"{m.group(1)} por cento", t)
    t = re.sub(r"\b(\d{1,3}(?:\.\d{3})+|\d+,\d+|\d+)\b", lambda m: _num(m.group(1)), t)
    return t


# Formas coloquiais/fonéticas (CORAA) ↔ forma padrão (Whisper, Teams). Aplicado aos DOIS lados.
EQUIVALENTES = {
    "nũ": "não", "cê": "você", "ocê": "você", "cês": "vocês", "ocês": "vocês",
    "tá": "está", "tô": "estou", "tava": "estava", "tavam": "estavam", "tão": "estão",
    "pra": "para", "pro": "para o", "pros": "para os", "pras": "para as", "pruma": "para uma",
    "né": "não é", "peraí": "espera aí", "pera": "espera", "sô": "senhor",
    "dum": "de um", "duma": "de uma", "numa": "em uma",
}
FRAGMENTO = re.compile(r"^[bcdfghjklmnpqrstvwxyz]{1,3}$")  # 'f', 'j', 'nts' (cortes/estalos no CORAA)


def sem_hesitacoes(t: str) -> str:
    return " ".join(w for w in t.split() if w not in HESITACOES)


def equivalencias(t: str) -> str:
    """Mapeia formas coloquiais para a padrão e remove fragmentos de palavra sem vogal."""
    saida = []
    for w in t.split():
        if FRAGMENTO.match(w):
            continue
        saida.append(EQUIVALENTES.get(w, w))
    return " ".join(" ".join(saida).split())
