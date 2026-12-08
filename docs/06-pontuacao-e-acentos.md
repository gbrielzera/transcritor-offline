# Pontuação e acentos — medições em reunião real (dezembro/2026)

Origem: a primeira reunião real gravada pelo aplicativo (cerca de 10 min, faixas de microfone e sistema). O conteúdo
é privado e não está no repositório; aqui ficam só as contagens. Modelo Turbo q5, PC de desenvolvimento, 4 threads.

## 1. A pontuação sumia

Depois do primeiro parágrafo o texto quase não tinha pontos nem vírgulas, e os parágrafos passavam a ser cortados
só pelo limite de tempo (~90 s). Correção testada: dar ao modelo uma frase já pontuada como dica (`--prompt`).

| Reunião de 10 min | Sem dica | Dica só no começo | Dica repetida |
|---|---|---|---|
| Fins de frase (. ! ?) | 5 | 183 | 173 |
| Vírgulas | 15 | 221 | 220 |
| Parágrafos | 9 | 22 | 22 |
| Palavras marcadas `[?]` | 60 | 39 | 40 |

Acerto de palavras, em ~20 min de CORAA com texto de referência (mesma normalização de docs/05):

| Configuração | WER | Fins de frase |
|---|---|---|
| Sem dica | 18,54% | 620 |
| Dica só no começo | 20,05% | 801 |
| **Dica repetida** | **18,47%** | 396 |

**Decisão:** dica repetida (`--carry-initial-prompt`), sempre ligada (`PedidoTranscricao.DicaPontuacao`). No CORAA a
pontuação já saía sem a dica: o problema não acontece em todo áudio. A frase não apareceu em nenhuma transcrição
medida. Mudar a frase exige medir de novo.

## 2. Acentos corrompidos na dica

O `whisper-cli` lê os argumentos na página de código do Windows (1252), mas o modelo espera UTF-8. Termos acentuados
do glossário chegavam como bytes inválidos. Confirmado pelos bytes que o motor devolve numa mensagem de erro; o
efeito disso na transcrição não foi medido separadamente.

**Correção:** `ArgumentoUtf8.Preparar` monta o argumento de modo que o motor receba exatamente o UTF-8; se a página
de código não permitir, envia sem acentos. Há teste com o motor real. Só foi verificado na página 1252.

## 3. Dica de pontuação junto com o glossário

Os dois usam o mesmo campo: na 2ª passada vai a frase pontuada seguida dos termos. Reunião de 10 min, glossário de
18 termos, partes de 5 min: 166 fins de frase, 22 parágrafos, 34 marcas `[?]` e várias grafias de nomes e siglas
passaram a sair como no glossário. Sem texto de referência, não dá para dizer quantas estão certas. Tempo: 1360 s,
contra 633 s sem glossário.

Teste de dano (o mesmo de docs/05, seção 3): ~20 min de CORAA, glossário de 113 termos que não são falados, partes de
5 min.

| Configuração | WER | Palavras omitidas | Fins de frase |
|---|---|---|---|
| Só os termos (versão 0.1.0) | 21,43% | 290 | 198 |
| Frase pontuada + termos | **18,43%** | 177 | 379 |

Nenhum termo do glossário apareceu mais vezes que no texto de referência; um ajuste de repetição pelo
pós-processamento. É uma única execução de cada, e a diferença de WER inclui também a variação entre execuções.
