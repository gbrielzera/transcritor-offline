# Etapa 3 — Prova de conceito: resultados

Hardware: i5-10400F (6 núcleos/12 threads), 16 GB RAM, **somente CPU** (backend AVX2 "haswell"), Windows 11 26300.
Software: whisper.cpp b5907 (build oficial x64), FFmpeg 8.1 LGPL, VAD Silero v6.2.0. 6 threads, beam 5, idioma `pt`, prioridade baixa.
Todos os modelos verificados contra os SHA-1 oficiais.

> Áudios sintéticos (voz TTS "Maria" do Windows) **validam o pipeline e comportamentos específicos**
> (alucinação, números, termos). Não medem a qualidade em reuniões reais: isso depende das gravações do usuário.

## Teste 1 — Fluxo ponta a ponta (30 s de fala TTS)
| modelo | VAD | WER | CER | termos críticos | tempo | × tempo real | RAM pico |
|---|---|---|---|---|---|---|---|
| large-v3-turbo-q5_0 | sim | 3,6% | 4,3% | 6/6 | 19,5 s | 0,69 | 839 MB |

Os 2 "erros" eram só formato de número ("dois milhões e trezentos" × "2 milhões e 300"). Daí a convenção de gabarito em `bench/README.md`.

## Teste 2 — Alucinação em silêncio e ruído (3,8 min: 3 frases + 60 s de silêncio + 60 s de ruído rosa + 60 s de ruído marrom + 30 s de silêncio)
| modelo | VAD | WER | palavras inventadas | tempo | × tempo real | RAM pico |
|---|---|---|---|---|---|---|
| large-v3-turbo-q5_0 | **sim** | **0%** | **0** | 20,7 s | 0,09 | 849 MB |
| large-v3-turbo-q5_0 | não | 507% | 141 | 162,5 s | 0,71 | 915 MB |

Sem VAD o modelo produziu:
- **frase-fantasma** "Legenda por Sônia Ruberti" (2×), um crédito de legenda vindo dos dados de treino;
- **loop de repetição**: a mesma frase real repetida 13× durante o ruído.

**Conclusão:** o VAD é obrigatório (fica ligado por padrão). Ele elimina as alucinações deste teste e acelera em ~8× quando há silêncio, porque não processa trechos sem fala.
Ainda faltam: um detector de frases-fantasma/repetição como 2ª linha de defesa, para casos em que o VAD deixa passar ruído com cara de voz.

## Teste 2b — Pós-processador (2ª linha de defesa) — `bench/pos_processar.py`
Aplicado ao mesmo áudio **sem VAD** (pior caso):

| saída | WER | inserções | omissões |
|---|---|---|---|
| bruta do whisper (sem VAD) | 507% | 141 | 0 |
| após pós-processador | 37% | **0** | 11 |
| com VAD + pós-processador | **0%** | 0 | 0 |

- O detector removeu o fantasma "Legenda por Sônia Ruberti" e 13 repetições. Cada remoção fica registrada em `*_removidos.txt` com horário (auditável, nada some em silêncio).
- **As 11 omissões são uma frase real que o modelo sem VAD perdeu** (o loop "engoliu" a fala). Pós-processamento não recupera o que não foi ouvido. **VAD = defesa principal, pós-processador = defesa secundária.**
- O mesmo script gera o TXT final: parágrafos por pausa (≥ 2 s) ou duração (≥ 90 s, quebrando em fim de frase), `[hh:mm:ss]` por parágrafo, `[palavra?]` para probabilidade < 0,40. **O limiar ainda precisa ser calibrado com áudio real**: voz sintética quase não gera palavras incertas.

## Teste 2c — Velocidade × threads (Turbo q5 + VAD, 2,8 min de fala contínua, prioridade baixa)
| threads | tempo | × tempo real | estimativa p/ 1 h de fala | RAM |
|---|---|---|---|---|
| 2 | 267 s | 1,58 | ~95 min | 958 MB |
| 4 | 143 s | 0,85 | ~51 min | 963 MB |
| 6 | 121 s | 0,72 | ~43 min | 965 MB |
| 8 | 103 s | 0,61 | ~37 min | 966 MB |
| 12 | 93 s | 0,55 | ~33 min | 965 MB |

- Retorno decrescente: de 6 para 12 threads, o dobro de CPU rende só ~24% a menos de tempo. A RAM não muda com as threads (~1 GB).
- **Padrão proposto: metade dos núcleos lógicos, em prioridade baixa**, para manter o PC usável. Um modo "usar todo o processador" fica em Avançado, para quando o PC estiver livre (ex.: à noite).
- Ressalva: os testes rodaram com downloads em paralelo. As diferenças pequenas (4 → 6 → 8) têm ruído de medição.
- Reunião real tem pausas (o VAD as pula), então o tempo tende a ser **menor** que o de fala contínua.
- Isso vale para o i5-10400F. O i7 de 11ª geração do trabalho precisa ser medido: notebooks costumam ter 4 núcleos e reduzir o clock quando esquentam.

## Teste 2d — Glossário (nomes e siglas difíceis)
Áudio TTS com 6 frases, 82 palavras e 18 termos difíceis (Thaynara, Kleberson, eSocial, Supravizio, SIGEP, PJe, SEFAZ, CNAB, Sicredi, Datasul…).
Glossário "completo" = os 18 termos + 95 distratores (nomes, siglas fiscais e de TI), simulando a lista de 50–300 termos do usuário. Turbo q5 + VAD.

| estratégia | custo | WER | termos certos |
|---|---|---|---|
| sem glossário | 1 passada | 17,1% | 5/18 |
| prompt com a **lista inteira** (113 termos) | 1 passada | **23,2%** (pior) | 5/18 + alucinou "Legenda por Sônia Ruberti" |
| prompt só com os 18 termos certos (teto teórico) | 1 passada | 7,3% | 13/18 |
| **2 passadas**: seleção automática (`selecionar_termos.py`) → prompt | 2 passadas | 8,5% | 12/18 |
| 1 passada + **grafia do glossário** (casamento fonético exato) | 1 passada | 6,1% | 14/18 |
| 2 passadas + grafia do glossário | 2 passadas | **4,9%** | 14/18 |

Conclusões (provisórias):
- **Jogar o glossário inteiro no prompt piora o resultado.** O prompt é truncado em ~224 tokens e confunde o modelo. Confirma a necessidade de seleção.
- A seleção automática achou 17 dos 18 termos certos, com 7 distratores, e chegou perto do teto teórico.
- A **correção de grafia** só troca a palavra quando a pronúncia aproximada é idêntica (ex.: "Tainara" → "Thaynara", "Cicredi" → "Sicredi"). Ela teve o maior ganho por custo. Cada troca fica registrada no relatório.
- Ainda erram: siglas curtas soletradas (OS → "US", PJe → "PEGI") e nomes com pronúncia diferente da grafia (Deivid → "David").

**Ressalvas honestas:**
1. É voz sintética e um único teste.
2. As regras fonéticas foram escritas por mim conhecendo este conjunto, então **há risco de sobreajuste**. Precisam ser validadas em áudio real e num glossário que eu não tenha visto.
3. Falta medir **falsos positivos** da correção de grafia: palavra comum com a mesma pronúncia de um termo do glossário. Exemplo: um "caixa" comum viraria "Caixa", o banco. No teste houve um caso limítrofe: "O Ellington" virou "Wellington" e o artigo "O" foi absorvido, o que aqui estava certo.

## Teste 3 — Comparação entre modelos (parcial: Turbo q5 × Large-v3 q5)
12 threads, prioridade normal, CPU.

**Glossário (82 palavras, 18 termos difíceis):**
| modelo | estratégia | WER | termos | tempo | RAM |
|---|---|---|---|---|---|
| Turbo q5 | sem glossário | 17,1% | 5/18 | 17 s | 0,85 GB |
| Large-v3 q5 | sem glossário | 18,3% | — | 32 s | 2,0 GB |
| Turbo q5 | 1 passada + grafia | 6,1% | 14/18 | 17 s | 0,85 GB |
| Large-v3 q5 | 1 passada + grafia | 8,5% | 13/18 | 32 s | 2,0 GB |
| Turbo q5 | 2 passadas + grafia | 4,9% | 14/18 | ~35 s | 0,85 GB |
| **Large-v3 q5** | **2 passadas + grafia** | **2,4%** | **16/18** | ~65 s | 2,0 GB |

**Alucinação (3,8 min com silêncio e ruído):**
| modelo | VAD | WER | inventadas |
|---|---|---|---|
| Turbo q5 | sim | 0% | 0 |
| Large-v3 q5 | sim | 0% | 0 |
| Turbo q5 | não | 507% | 141 |
| Large-v3 q5 | não | 93% | 5 |

Leitura provisória:
- Sem ajuda, os dois empatam.
- **Com o glossário na 2ª passada, o Large-v3 aproveita melhor as dicas**: acertou "OS" e "Deivid", que o Turbo errou. Faz sentido técnico: o decoder do Large-v3 tem 32 camadas, contra 4 do Turbo, e é o decoder que usa o prompt.
- Custo do Large-v3 q5: ~2× mais tempo e ~2,4× mais RAM (2 GB, cabe com folga em 16 GB).
- Sem VAD, o Large-v3 alucina bem menos que o Turbo. Com VAD, os dois zeram.
- **Amostra minúscula (1 áudio sintético).** Serve para decidir o que testar com as reuniões reais, não para escolher o modelo final.

## Teste 4 — Fala REAL: CORAA (PT-BR espontâneo)
**Conjunto:** 5 arquivos de ~4 min (20 min no total, 274 trechos), um por sotaque/corpus: Minas Gerais (C-ORAL), Recife (NURC), São Paulo capital (SP2010), São Paulo interior (ALIP) e TEDx.
Os trechos foram sorteados com semente fixa (42), só PT-BR, sem votos negativos na anotação, ≥ 3 palavras, e concatenados com 1 s de silêncio.
Ferramenta: `bench/coraa_baixar.py`. Baixa **só os trechos sorteados** por leitura parcial HTTP: 277 MB em vez dos 1,2 GB do zip. Licença: CC BY-NC-ND 4.0; uso pessoal de avaliação, nada é redistribuído.

**Normalização da avaliação (igual nos dois lados):**
- `--extenso`: números por extenso (o CORAA escreve "noventa por cento", o Whisper "90%") e sem hesitações ("eh", "ah").
- `WER_equiv`: iguala as formas coloquiais do CORAA às padrão que o Whisper e o Teams escrevem ("nũ" = "não", "cê/ocê" = "você", "tá" = "está", "pra" = "para") e remove fragmentos sem vogal ("f", "j"). Os dois números são reportados lado a lado.

Primeiros números (Minas Gerais, o corpus mais difícil: conversa espontânea com sobreposição):
| modelo | VAD | WER | WER_equiv | tempo (4,2 min) | RAM |
|---|---|---|---|---|---|
| Turbo q5 | padrão | 25,9% | 21,6% | 148 s | 1,0 GB |
| Large-v3 q5 | padrão | 26,8% | 22,3% | 240 s | 2,2 GB |
| Turbo q5 | **sem VAD** | — | **19,6%** | 201 s | 1,0 GB |
| Turbo q5 | VAD "sensível" (limiar 0,35, pad 200, sil 300) | — | 27,6% | 161 s | 1,0 GB |

- **Em fala real e densa, o VAD padrão custa ~2 pontos de WER** (omissões: 58 com VAD, 50 sem). No silêncio, porém, ele é indispensável (Teste 2). → varredura de parâmetros do VAD em andamento (`bench/varrer_vad.py`), medindo **as duas coisas juntas**.
- A configuração "sensível" piorou; deixar o VAD mais permissivo não é automaticamente melhor.
- Ainda não analisei o erro dos sotaques restantes.

### Teste 4b — Varredura do VAD (Turbo q5; ~12 min de fala real + teste de silêncio/ruído)
WER_equiv por arquivo; "inventadas" = palavras inseridas no teste de alucinação.

| configuração | Minas | Recife | SP capital | média | inventadas |
|---|---|---|---|---|---|
| sem VAD | 19,6% | 28,2% | 15,8% | 21,2% | **141** |
| VAD padrão | 21,6% | 26,9% | 17,5% | 22,0% | 0 |
| **pad 400 ms** | 20,6% | 27,3% | **15,1%** | **21,0%** | **0** |
| pad 400 + silêncio mín 500 ms | 20,6% | 28,4% | 16,1% | 21,7% | 0 |
| pad 200 ms | 21,1% | 29,5% | 17,0% | 22,5% | 0 |
| silêncio mín 500 ms | 22,7% | 26,9% | 18,5% | 22,7% | 0 |
| limiar 0,35 | 20,2% | 30,8% | 18,4% | 23,1% | 0 |
| fala mín 100 ms | 31,9% | 28,6% | 17,0% | 25,9% | 0 |

- **Escolha provisória: `-vp 400`** (margem de 400 ms em cada trecho de fala). Melhor média e zero invenções.
- O ganho sobre o VAD padrão é de ~1 ponto, pequeno para uma amostra deste tamanho. As diferenças entre configurações variam muito de um arquivo para outro (ex.: "fala mín 100 ms" só piora muito em Minas). Revalidar com as reuniões reais e confirmar com o Large-v3.

## Teste 5 — Vídeos reais do usuário (5 apresentações de trabalho, 12,3 min, sem gabarito)
Turbo q5 e Large-v3 q5, VAD com `-vp 400`, pós-processador. Análise qualitativa: sem gabarito não há WER.

| vídeo | duração | [?] Turbo | [?] Large-v3 | removidos Large-v3 |
|---|---|---|---|---|
| Vídeo 1 | 2,4 min | 3 | 5 | 0 |
| Vídeo 2 | 2,1 min | 1 | 1 | 0 |
| Vídeo 3 | 4,6 min | 7 | 19 | **5 duplicações** |
| Vídeo 4 | 1,4 min | 1 | 1 | 0 |
| Vídeo 5 | 1,9 min | 2 | 0 | 0 |

**Achado: o Large-v3 gerou trechos duplicados no meio de fala real** (uma frase curta 3×, um bloco de 62 palavras repetido).
- Assinatura objetiva: **segmentos com duração ~0,1 s contendo 7–62 palavras**, ou seja, texto gerado sem áudio correspondente.
- → nova regra no pós-processador: **remove segmentos com > 8 palavras/s** (fala humana fica em 2–4). Ela removeu as 5 duplicações e **nada nos outros 9 textos**. Cada remoção fica registrada.

**Turbo × Large-v3 nestes vídeos:**
- O Turbo saiu bem mais legível: frases curtas com ponto final, parágrafos naturais e nenhuma duplicação.
- O Large-v3 quase não usa ponto final; escreve tudo com vírgulas, em segmentos de até 30 s. O pós-processador agora força a quebra de parágrafo em 90 s (máximo de 60 s × 1,5), mas a quebra pode cair no meio da frase.
- Acertos pontuais do Large-v3 em grafia de palavras e de um endereço de e-mail ditado.
- A confiança por palavra do Large-v3 é mais baixa em geral, então **o limiar de `[palavra?]` precisa ser calibrado por modelo**.

## Teste 6 — 4 modelos × 5 sotaques (CORAA, 20 min, VAD `-vp 400`, CPU 12 threads)
WER_equiv (%). "pós" = após o pós-processador (fantasmas, repetições e **densidade > 8 palavras/s**). Inserções somadas nos 5 arquivos.

| modelo | saída | MG | Recife | SP cap. | SP int. | TEDx | **média** | inserções | × tempo real | RAM |
|---|---|---|---|---|---|---|---|---|---|---|
| Turbo q5 | bruto = pós | 20,6 | 27,3 | 15,1 | 24,7 | 17,9 | **21,1** | 60 | **0,71** | **1,0 GB** |
| Turbo | bruto | 20,4 | 30,6 | 14,6 | 22,7 | 16,6 | 21,0 | 69 | 0,77 | 2,0 GB |
| Turbo | pós | 20,4 | 27,6 | 14,6 | 22,7 | 16,6 | 20,4 | 54 | 0,77 | 2,0 GB |
| Large-v3 q5 | bruto | 29,8 | 26,5 | 17,3 | 24,5 | 10,9 | 21,8 | 110 | 1,02 | 2,2 GB |
| **Large-v3 q5** | **pós** | 19,6 | 26,2 | 17,7 | 24,5 | **10,9** | **19,8** | 52 | 1,02 | 2,2 GB |
| Large-v3 | bruto | 37,4 | 74,8 | 16,8 | 54,8 | 11,6 | 39,1 | **493** | 1,23 | 4,1 GB |
| Large-v3 | pós | 20,6 | 34,3 | 17,1 | 31,1 | 11,6 | 22,9 | 82 | 1,23 | 4,1 GB |

Conclusões:
1. **A regra de densidade (criada com os vídeos do usuário) é decisiva para a família Large-v3.** Ela derrubou as inserções de 493 → 82 no Large-v3 e de 110 → 52 no Large-v3 q5. No Turbo q5 não mexeu em nada, ou seja, nenhum falso positivo.
2. **Large-v3 completo (sem quantização) está descartado:** pior média, mais alucinação, 4 GB de RAM e o mais lento.
3. **Large-v3 q5 + pós teve a melhor média (19,8%)**, mas a diferença para o Turbo (20,4%) e o Turbo q5 (21,1%) é de 0,6–1,3 ponto, **dentro do ruído** para ~4 min por sotaque. Os resultados variam muito por arquivo: o Large-v3 q5 vence com folga no TEDx (fala preparada) e perde em SP capital.
4. O Turbo completo não justifica o dobro de RAM em relação ao Turbo q5.
5. Custo: Large-v3 q5 ≈ 1,0× o tempo do áudio com 12 threads, ~1,4× mais lento que o Turbo q5. Com metade dos núcleos (o padrão para o PC continuar usável), 1 h de reunião deve levar ~1,5–2 h neste PC (estimativa a medir).

**Situação dos candidatos:**
- **Large-v3 q5 + pós:** melhor WER médio e melhor aproveitamento do glossário (16/18 contra 14/18 no Teste 2d). Pontua mal (vírgulas, parágrafos longos) e precisa da regra de densidade.
- **Turbo q5:** quase empatado em WER, o mais rápido e leve, com texto mais legível (pontuação e parágrafos).
- A decisão depende das reuniões reais do usuário, com gabarito, e da comparação com o Teams. Até lá, os dois seguem candidatos e o app suportará ambos (seleção em "Avançado").

_Pendentes: large-v3-turbo (sem quantização) e large-v3 (sem quantização), ainda baixando. Depois, CORAA e as reuniões reais._
