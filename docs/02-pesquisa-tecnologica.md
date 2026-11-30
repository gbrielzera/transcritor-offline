# Etapa 2 — Pesquisa tecnológica e arquitetura recomendada

Data: 2026-11-28. Fontes no final. **Nada aqui é benchmark nosso**: números de terceiros servem só para escolher o que testar. A decisão de modelo sai da PoC (Etapa 3).

---

## 1. Achados que mudam o plano

### 1.1 Captura "só do app da reunião" — dois problemas sérios
1. **Versão do Windows.** A Microsoft documenta como mínimo o **Windows 10 build 20348**. Esse build corresponde ao Windows Server 2022; o Windows 10 doméstico/corporativo para no 19045 (22H2). Na prática: **process loopback = Windows 11**. No Windows 10 a inicialização falha.
2. **Teams novo.** Há relatos (issue no repositório de exemplos da Microsoft e fórum do OBS) de que a captura por processo **não pega o áudio do Teams novo (ms-teams.exe)**, embora funcione com Zoom, Slack e Teams no navegador. O motivo não está confirmado; uma hipótese é o áudio ser renderizado por processos filhos `msedgewebview2`.

**Consequência:** a captura por aplicativo deixa de ser a base e vira **melhoria opcional**, condicionada ao smoke test. A estratégia passa a ser:

| Ordem | Método | Windows | Captura | Observação |
|---|---|---|---|---|
| 1 | Loopback por processo (Teams + filhos webview2) | 11 | Só a reunião | Se o smoke test confirmar que funciona com o Teams do usuário |
| 2 | Loopback do dispositivo de saída usado pela reunião | 10 e 11 | Tudo o que tocar nesse dispositivo | Funciona sempre; sons do Windows entram, mas o VAD e o Whisper tendem a ignorar ruídos curtos. Música ou vídeo com fala entrariam no texto → orientar o usuário |
| — | Dispositivo de áudio virtual (VB-Cable etc.) | — | — | **Descartado**: exige admin/driver |

Microfone: captura WASAPI normal, como usuário comum (depende de a política da empresa permitir apps desktop acessarem o microfone).

### 1.2 Modelos — candidatos
Tamanhos oficiais do repositório de modelos do whisper.cpp:

| Modelo | Arquivo | Tamanho | Observação |
|---|---|---|---|
| large-v3 | ggml-large-v3.bin | ~3,1 GB | 32 camadas de decoder |
| large-v3 q5_0 | ggml-large-v3-q5_0.bin | ~1,1 GB | quantizado |
| large-v3-turbo | ggml-large-v3-turbo.bin | ~1,6 GB | decoder reduzido de 32 → 4 camadas (809M vs 1,55B parâmetros) |
| large-v3-turbo q8_0 | ggml-large-v3-turbo-q8_0.bin | ~874 MB | |
| large-v3-turbo q5_0 | ggml-large-v3-turbo-q5_0.bin | ~574 MB | |

- **Não encontrei comparação oficial Turbo vs Large-v3 em PT-BR.** Em outros idiomas, os dois ficam próximos; há conjuntos em que o Turbo perde de forma relevante (ex.: Common Voice ~9,9 vs ~12,6 de WER em uma tabela de terceiros). Por isso **temos que medir** no nosso áudio.
- **Fine-tunes PT de terceiros** (ex.: large-v3 ajustado em Common Voice PT): números bons no próprio conjunto de teste, mas fala lida ≠ reunião. Entram na PoC como candidatos, com conversão para ggml e checagem de licença.
- **NVIDIA Parakeet-TDT-0.6B-v3** (CC-BY-4.0, segundo o card): rápido, mas foi treinado com **português europeu**. Há números de terceiros piores que o Whisper em PT, e ele não roda no whisper.cpp. **Fica fora da v1.**
- **Restrição de disco (~5 GB):** comporta, por exemplo, large-v3 completo (3,1 GB) + um Turbo quantizado, ou dois quantizados.

### 1.3 whisper.cpp (licença MIT)
- Backends: **CPU** (sempre), **Vulkan** (multifabricante: AMD, Intel, NVIDIA), **CUDA** (NVIDIA), **OpenVINO** e **SYCL** (Intel).
- Quantização inteira (q5_0, q8_0…) para menos RAM e disco.
- **VAD Silero integrado** (modelo pequeno separado). É peça-chave contra alucinações em silêncio.
- Para nós: no PC de dev (RX 7600) testamos **Vulkan**; no PC alvo (i7 11ª com Iris Xe provável) testamos **CPU vs Vulkan vs OpenVINO**. Sem promessa: precisa medir e conferir se a **precisão** não muda entre backends.

### 1.4 Decodificação de arquivos importados
| Opção | Formatos | Licença/distribuição | Avaliação |
|---|---|---|---|
| **Media Foundation** (nativo do Windows) | WAV, MP3, AAC/M4A, MP4, FLAC, ALAC, Opus (Win10+) | Sem custo, nada para distribuir | Pode faltar Ogg Vorbis, MKV e WebM sem extensões da Store |
| **FFmpeg build LGPL** (exe separado) | Praticamente tudo | LGPL: usar build LGPL (sem x264/GPL), distribuir licença e indicar o código-fonte | Mais robusto; +~80–100 MB na pasta |

**Recomendação:** **FFmpeg LGPL como `ffmpeg.exe` separado** (invocado como processo, sem linkar). Cobre todos os formatos, reamostra corretamente para 16 kHz e evita surpresas de codec no PC corporativo. Media Foundation fica como alternativa caso o antivírus barre o ffmpeg.exe (smoke test).

### 1.5 Conjunto de avaliação
- **Gabarito próprio**: 2–3 trechos de ~5 min das suas reuniões, com a transcrição do Teams do mesmo áudio.
- **CORAA (PT-BR espontâneo, ~290 h)**: licença CC BY-NC-ND 4.0. Uso pessoal e não comercial para avaliação é compatível; não redistribuímos. Usamos um subconjunto pequeno.

---

## 2. Stack da aplicação — comparação

| Critério | **C# / .NET (WPF) + Whisper.net/whisper.cpp + NAudio** | Python + PySide6 + pywhispercpp/faster-whisper |
|---|---|---|
| Executável portátil sem instalar nada | Sim (self-contained, pasta única) | Sim (PyInstaller/Nuitka), porém maior |
| Antivírus/EDR corporativo | Menor risco (binário .NET comum) | **Alto risco de falso positivo** com PyInstaller |
| WASAPI loopback / process loopback | NAudio (MIT) + interop COM para process loopback | Bibliotecas de terceiros menos maduras para process loopback |
| Integração whisper.cpp | Whisper.net (MIT, runtimes CPU/Vulkan/CUDA/OpenVINO) ou `whisper-cli.exe` | pywhispercpp; ou faster-whisper (CTranslate2, sem Vulkan) |
| Memória / tamanho | UI leve; ~70–150 MB sem modelos | Maior (interpretador + Qt) |
| Manutenção | Uma linguagem, tipagem forte | Rápido para prototipar |

**Recomendação: C# / .NET 10 LTS + WPF**, portátil e self-contained.
- **Python fica restrito ao ambiente de desenvolvimento**, para o harness de benchmark (WER/CER com `jiwer`, relatórios). O usuário final nunca precisa dele. Python 3.14 já está instalado neste PC.
- O .NET SDK **não** está instalado neste PC; será instalado no PC de dev quando chegarmos à Etapa 4 (com sua autorização).

---

## 3. Arquitetura recomendada

```
App.exe (WPF, UI)
 ├─ Recorder        → WASAPI: mic + (processo | dispositivo de saída) → 2 faixas WAV escritas em blocos
 ├─ MediaImport     → ffmpeg.exe (LGPL) → WAV 16 kHz mono (o original nunca é tocado)
 ├─ Jobs            → fila de transcrição, checkpoint por segmento em disco (JSON)
 ├─ ModelStore      → download/importação manual + SHA-256, lista de modelos conhecidos
 └─ Export          → TXT (DOCX depois)

TranscriberWorker.exe (processo separado, prioridade BAIXA)
 ├─ VAD (Silero)    → segmentos de fala por faixa
 ├─ Echo filter     → descarta no mic o que é vazamento da faixa da reunião
 ├─ ASR (whisper.cpp)→ texto + timestamps + probabilidade por palavra
 ├─ 2ª passada      → glossário por segmento / reprocessamento de baixa confiança
 └─ Merge           → ordena faixas por tempo, parágrafos, [palavra?], [00:12:45]
```

Por que o motor fica num **processo separado**:
1. **Prioridade baixa e limite de threads** aplicados ao processo inteiro, sem afetar a UI (seu requisito de "usar o PC enquanto processa").
2. **Falta de memória ou crash no motor não derruba o app**; o job retoma do último checkpoint.
3. **Motor substituível**: trocar whisper.cpp por outro exige só um novo worker com o mesmo contrato (JSON in/out). Sem abstrações extras dentro do app.

---

## 4. Próximo passo proposto: smoke test + PoC (Etapa 3)

### 4.1 Smoke test no PC corporativo (prioridade máxima, ~1 dia de trabalho)
Pasta portátil com:
1. `whisper-cli.exe` oficial + modelo pequeno → **abre? o antivírus bloqueia?**
2. Mini-gravador de teste (exe) → **grava o microfone? process loopback do Teams funciona? loopback do dispositivo funciona?**
3. `ffmpeg.exe` LGPL → **executa?**

Você leva a pasta (zip/pendrive) ao PC da empresa, roda os 3 testes e me traz os resultados. Também: **versão do Windows** (`winver`) e **qual Teams** (app novo ou navegador).

### 4.2 PoC de qualidade (no PC de dev, RX 7600 + CPU)
- Script de benchmark: arquivo → ffmpeg → whisper.cpp → TXT + JSON; mede tempo, RAM e CPU.
- Matriz inicial: {large-v3, large-v3-q5_0, turbo, turbo-q8_0, turbo-q5_0} × {CPU, Vulkan} × {sem VAD, com VAD}.
- Métricas: WER, CER, erros em nomes/siglas/números (lista anotada), contagem de alucinações em trechos de silêncio.
- Depois, repetir os 2–3 melhores no **i7 do trabalho** para medir o tempo real em CPU.

---

### 4.3 Nova ordem proposta (após o usuário informar que tem reuniões do Teams em .mp4)
1. **Incremento 1 — Importar MP4 → transcrever → TXT** (sem gravação). Não depende de nenhuma captura de áudio, entrega valor imediato e já é a PoC de qualidade.
2. As gravações .mp4 do Teams **com transcrição do Teams** (se existir) formam o conjunto de comparação ideal: mesmo áudio, transcrição do Teams pronta.
3. A gravação própria (mic + loopback) vem depois, já sabendo qual modelo/configuração vence.

## 5. Atualização da especificação (precisa da sua confirmação)
- **RF1 muda**: captura por aplicativo passa a ser "quando funcionar" (Windows 11 + validação com o Teams). Padrão garantido: **loopback do dispositivo de saída + microfone**. O efeito colateral (sons do sistema podem entrar) é atenuado pelo VAD.

---

## Fontes
- whisper.cpp (README, backends, quantização, VAD): https://github.com/ggml-org/whisper.cpp · https://raw.githubusercontent.com/ggml-org/whisper.cpp/master/README.md
- Modelos ggml e tamanhos: https://huggingface.co/ggerganov/whisper.cpp · https://raw.github.com/ggerganov/whisper.cpp/master/models/README.md
- Whisper.net (MIT, runtimes): https://github.com/sandrohanea/whisper.net · https://www.nuget.org/packages/whisper.net.runtime.vulkan
- Process loopback (requisitos): https://learn.microsoft.com/en-us/windows/win32/api/audioclientactivationparams/ne-audioclientactivationparams-audioclient_activation_type · https://learn.microsoft.com/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample · https://www.github.com/mackron/miniaudio/issues/484
- Teams novo e process loopback: https://github.com/microsoft/Windows-classic-samples/issues/414 · https://obsproject.com/forum/threads/application-audio-capture-beta-doesnt-work-in-new-teams-app.171446/ · https://qiita.com/HexagramNM/items/b12e977ecd5ea804f8a5
- Turbo vs v3 (terceiros, não PT): https://arxiv.org/pdf/2506.04076 · https://huggingface.co/deepdml/whisper-large-v3-turbo/blob/d38c8306d95fd73ca4dbb956364b0a50fbef9b1f/README.md?code=true
- Fine-tune PT: https://huggingface.co/zuazo/whisper-large-v3-pt
- Parakeet v3: https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3 · https://build.nvidia.com/nvidia/parakeet-tdt-0_6b/modelcard
- CORAA: https://arxiv.org/abs/2110.15731v2 · https://huggingface.co/datasets/gabrielrstan/CORAA-v1.1/blob/main/README.md
- FFmpeg licença: https://www.ffmpeg.org/legal.html · https://github.com/BtbN/FFmpeg-Builds/releases/tag/latest
- Media Foundation formatos: https://learn.microsoft.com/en-us/windows/win32/medfound/supported-media-formats-in-media-foundation · https://learn.microsoft.com/en-ca/windows/win32/medfound/audio-subtype-guids
