# Transcritor de Áudio Offline — Especificação (Etapa 1, APROVADA em 2026-11-28)

## Contexto
Uso pessoal: gravar reuniões online no PC corporativo (sem admin) e transcrevê-las depois, localmente, em PT-BR, com qualidade **comprovadamente** superior à transcrição do Teams. Nada de assistente de reuniões: só gravar/importar → transcrever → salvar TXT.
Princípio: menos funcionalidades, mais precisão, zero custo, 100% local.

## 1. Decisões confirmadas pelo usuário
| Tema | Decisão |
|---|---|
| Captura | Voz do usuário (microfone) + voz dos participantes da chamada; **sem** sons do Windows/outros apps |
| Saída de áudio | Varia (headset ou caixas de som) → tratar eco/duplicação |
| Duração | Até 1h, raramente 2h |
| Windows | Windows 10 atualizado + 11 |
| Usuários | Só o próprio usuário |
| PC alvo | Corporativo, **sem admin**, i7 11ª gen, ~16 GB RAM (provável iGPU Intel) |
| PC de dev/benchmark | i5-10400F, AMD RX 7600 8 GB, 16 GB, Win11 26300, ~48 GB livres |
| Distribuição | Portátil (pasta/zip), sem instalação |
| Prioridade | Precisão; aceita horas de processamento **em segundo plano sem atrapalhar o uso do PC** |
| Idioma | Só PT-BR (com termos em inglês) → idioma forçado `pt` |
| Vocabulário crítico | Siglas, nomes de pessoas, termos técnicos, números/valores |
| Glossário | Sim, 50–300 termos |
| Baixa confiança | Mostrar palpite marcado `[palavra?]`; nunca inventar |
| Timestamps | Um por parágrafo `[00:12:45]` |
| Revisão no app | Não (só salvar) |
| Exportação | TXT (UTF-8) na v1; DOCX em incremento posterior |
| Armazenamento | Pasta fixa escolhida pelo usuário |
| Modelos | Até ~5 GB em disco (vencedor + 1 alternativa) |
| Avaliação | Transcrições do Teams obtíveis; gabarito manual: poucos trechos curtos |
| Teams | App desktop instalado (não web) → maior risco do process loopback (ver pesquisa §1.1) |
| Gravações existentes | Usuário já tem reuniões do Teams em .mp4 → importar/transcrever MP4 é fluxo central, não secundário |
| Erros mais graves | Nomes/siglas, frases inventadas, trechos perdidos, números (todos críticos) |

## 2. Requisitos funcionais (v1)
- **RF1 Gravação**: iniciar / pausar / retomar / finalizar; cronômetro; indicador claro de "GRAVANDO"; aviso de consentimento.
  - Faixa A: áudio do app da reunião via WASAPI *process loopback* (usuário escolhe o app: Teams, navegador…). Fallback: loopback do sistema inteiro, com aviso.
  - Faixa B: microfone (WASAPI captura).
  - Faixas separadas e sincronizadas; escrita incremental em disco (queda de energia perde só segundos).
  - Nenhuma transcrição durante a gravação.
- **RF2 Importação**: WAV, MP3, M4A, FLAC, OGG/Opus, MP4/MKV (só áudio). Original nunca alterado.
- **RF3 Transcrição sob demanda**: progresso, cancelamento, erros claros; prioridade baixa + limite de threads; checkpoint por segmento (retoma após fechar/desligar).
- **RF4 Exportação TXT**: parágrafos, pontuação, timestamp por parágrafo, `[palavra?]` em baixa confiança; confirmação antes de sobrescrever. Nome padrão: `AAAA-MM-DD_HHMM_<nome>.txt`.
- **RF5 Glossário**: arquivo de texto editável (um termo por linha), usado pela estratégia de 2 passadas.
- **RF6 Modelos**: download pela interface (mostrando tamanho antes) **ou** importação manual de arquivo (pendrive), com verificação SHA-256; seleção em "Avançado".
- **RF7 Configurações**: pasta de saída (com aviso se sincronizada pelo OneDrive), modelo, glossário. Lembra última pasta.

## 3. Requisitos não funcionais
- Roda como usuário comum: sem admin, sem drivers, sem dispositivo de áudio virtual, sem serviços.
- Offline após obter os modelos; zero telemetria; nenhum envio de áudio/texto.
- Fallback CPU sempre disponível; GPU (Vulkan/CUDA/Intel) só se validada.
- Nunca reduzir qualidade silenciosamente; avisar quando uma configuração perde precisão.
- Gravação de 2h estável sem perdas; transcrição de 2h sem estouro de RAM em 16 GB.

## 4. Estratégia de qualidade (sugestões técnicas — cada uma só entra se o benchmark provar ganho)
1. **Anti-alucinação**: VAD (Silero, suportado no whisper.cpp) + detecção de loops/frases-fantasma ("Legendas pela comunidade Amara.org" etc.).
2. **Eco com caixa de som**: detectar fala do mic que é vazamento da Faixa A (correlação/energia por janela) e não transcrevê-la duas vezes.
3. **Segmentação** por silêncios do VAD, com sobreposição e deduplicação por timestamps de palavra.
4. **Glossário em 2 passadas**: 1ª passada → termos foneticamente próximos por segmento → re-decodificar o **áudio** do segmento com esses termos no prompt.
5. **Reprocessamento de baixa confiança** (ex.: beam maior / temperatura) — sem reescrita generativa.
6. Preparação de áudio mínima (reamostragem 16 kHz correta, normalização só se medida como útil).

## 5. Restrições e riscos principais
- **R1 (maior risco)**: TI corporativo bloquear .exe portátil não assinado (SmartScreen/AppLocker/antivírus) → teste antecipado no PC alvo.
- R2: rede corporativa bloquear Hugging Face → importação manual de modelo.
- R3: política da empresa sobre gravação/armazenamento — responsabilidade do usuário; app exibe aviso.
- R4: velocidade em CPU do i7 desconhecida → medir na PoC, não presumir.
- R5: gabarito pequeno → resultados vs Teams com incerteza; complementar com dataset público PT-BR; evitar viés do gabarito (revisar ouvindo o áudio; alternar rascunho Teams/nosso).

## 6. Critérios de aceitação (propostos)
- No conjunto de teste: WER e CER ≤ Teams, e erros em nomes/siglas/números ≤ Teams (reportados separadamente, todos os casos, inclusive onde perdemos).
- Zero frases inventadas em trechos de silêncio/ruído do conjunto de teste.
- Zero trechos perdidos/duplicados nas junções de segmentos (verificado vs gabarito).
- Grava 2h sem perda; recupera após encerramento forçado.
- Roda no PC corporativo sem admin; PC permanece utilizável durante a transcrição.

## 7. Próximas etapas (após aprovação desta especificação)
1. **Etapa 2 — Pesquisa** (documentação oficial): whisper.cpp (backends CPU/Vulkan/CUDA/SYCL/OpenVINO, VAD, quantizações), Large-v3 vs Turbo vs quantizados, alternativas PT-BR fine-tuned, licenças; WASAPI process loopback (build mínimo); FFmpeg (LGPL) vs Media Foundation; stack de UI (C#/.NET self-contained + Whisper.net/NAudio vs PySide6) — recomendação justificada.
2. **Smoke test corporativo**: exe portátil mínimo no PC alvo (abre? grava loopback de processo + mic? roda whisper.cpp?).
3. **Etapa 3 — PoC CLI**: importar áudio → transcrever → TXT; medir tempo/RAM/CPU; comparar modelos e estratégias; harness WER/CER com métricas por categoria.
4. Etapas 4–7: arquitetura, incrementos, testes, distribuição portátil.

## 8. Questões pendentes (não bloqueiam a aprovação)
- Formato de armazenamento da gravação (WAV durante; converter para FLAC sem perdas ao final?).
- Transcrever no PC de casa (RX 7600) é opção técnica, mas depende da política da empresa — decisão do usuário.
- Detalhes finos da interface (layout exato) — definidos na Etapa 4.
