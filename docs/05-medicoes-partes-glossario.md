# Medições: divisão em partes e glossário (29–30/11/2026)

Modelo em todas: `large-v3-turbo-q5_0`, no mesmo pipeline do aplicativo, no PC de desenvolvimento.
"WER" = porcentagem de palavras erradas (menor é melhor), com números por extenso, sem hesitações e igualando
formas coloquiais (`normalizar(..., extenso=True, equiv=True)` em `bench/avaliar.py`).

## 1. Dividir o áudio em partes (usado para retomar)

Áudio: ~20 min de CORAA (cinco sotaques emendados). Para separar efeito real de acaso, repetido com o mesmo áudio
começando 47 s e 131 s depois (o trecho cortado foi descontado do gabarito, igual para os dois lados).

| Áudio | Inteiro | Partes de 5 min | Partes de 2 min |
|---|---|---|---|
| Original | **18,54%** | 23,71% | 20,59% |
| Começando em 47 s | **17,62%** | 18,23% | — |
| Começando em 131 s | **18,43%** | 18,83% | — |

- Inteiro foi melhor nas três comparações com 5 min: diferenças de 5,2, 0,6 e 0,4 ponto (mediana 0,6).
- A diferença grande do áudio original veio de trechos longos pulados; nas outras duas isso não se repetiu.
  Ou seja: a perda típica é pequena, mas há risco de perda grande.
- Limites: três amostras do mesmo material, emendado de clipes curtos (mais difícil que uma reunião real).

**Decisão:** sem glossário, o padrão é transcrever o arquivo inteiro. "Salvar o andamento a cada 5 min" virou
opção em Avançado (desligada). Consequência aceita: no padrão, uma transcrição interrompida recomeça do zero.

## 2. Glossário

Áudio de ~4 min 40 s: CORAA com dois trechos iguais de fala sintética contendo 18 termos difíceis (36 ocorrências).

| Configuração | Termos certos |
|---|---|
| Sem glossário | 10/36 |
| Glossário, parte única, dica só no início | 25/36 |
| Glossário, dica repetida (`--carry-initial-prompt`) | 29/36 |
| Glossário, partes de 1 min | 27/36 |

- Teste de alucinação (fala + silêncios) com dica repetida: nenhuma palavra inventada.
- Parte do ganho "dica só no início" vem da correção de grafia do pós-processamento, não do modelo.
- Amostra pequena e voz sintética: indica direção, não o ganho esperado em reuniões reais.

**Decisão:** com glossário, o aplicativo continua dividindo em partes de ~5 min, para escolher os termos-dica pelo
que foi ouvido em cada trecho (no máximo 25 por vez). Isso carrega o custo de precisão da divisão; não foi medido
em áudio longo com muitos termos, se compensa.

## 3. Repetir a dica atrapalha o resto do texto?

Mesmos ~20 min de CORAA (nenhum nome do glossário é falado), glossário com 113 termos, partes de 5 min.

| Configuração | WER | Palavras omitidas | Observação |
|---|---|---|---|
| Sem glossário, partes de 5 min | 23,71% | 349 | referência |
| Glossário, dica só no início de cada parte | 38,55% | 760 | travou repetindo a mesma frase; 210 ajustes do pós-processamento |
| Glossário, dica repetida | **21,43%** | 290 | nenhum ajuste necessário |

- Nenhum termo do glossário foi inserido onde não foi falado, nas duas configurações.
- O travamento pode ter sido azar de uma execução, mas as duas medições (esta e a da seção 2) favorecem a repetição.

**Decisão:** `RepetirPrompt` ligado por padrão.

## 4. Pendente

- Proteção na 2ª passada: se o resultado de uma parte vier com muito menos palavras que o da 1ª passada
  (travamento), usar o da 1ª. Não implementada.
- Repetir as comparações com reuniões reais e gabarito próprio.
