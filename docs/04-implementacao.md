# Etapa 4/5 — Implementação (incremento 1: importar → transcrever → salvar TXT)

## Estrutura
```
Transcritor.sln
src/Transcritor.Core/          lógica, sem interface
  Configuracao/Caminhos.cs     layout portátil (motor\, modelos\, trabalho\) + caminhos.json opcional
  Motor/ProcessoExterno.cs     executa .exe com prioridade BAIXA, leitura de saída e cancelamento (mata a árvore)
  Motor/PreparadorAudio.cs     ffmpeg → WAV 16 kHz mono (original só é lido)
  Motor/MotorWhisperCli.cs     whisper-cli em processo separado (IMotorTranscricao = motor substituível)
  Texto/PosProcessador.cs      densidade, fantasmas, repetições, grafia do glossário, [palavra?], parágrafos
  Texto/Fonetica.cs, Glossario.cs  chave fonética PT-BR + seleção de termos (2ª passada)
  Transcricao/ServicoTranscricao.cs  orquestra: preparar → passada 1 → (glossário → passada 2) → pós
  Exportacao/ExportadorTxt.cs  nome padrão seguro, UTF-8 com BOM, gravação atômica (tmp + move)
src/Transcritor.App/           WPF (interface mínima)
tests/Transcritor.Core.Tests/  xUnit: paridade com o Python, normas de fidelidade, integração com o motor real
bench/                          ferramentas Python de avaliação (só desenvolvimento)
```

## Decisões
- **Motor em processo separado** (`whisper-cli.exe`), não DLL carregada no app: prioridade baixa no processo inteiro; falta de memória ou crash do motor não derruba a interface; trocar de motor = nova implementação de `IMotorTranscricao`.
- **Pós-processador portado do Python com testes de paridade.** As mesmas entradas precisam gerar exatamente o mesmo texto e o mesmo registro. As fixtures (`bench/gerar_fixtures.py`) usam só áudio sintético.
- **Tudo pesado no D:**: .NET SDK, pacotes NuGet, `bin/obj` (`Directory.Build.props`) e temporários. Use `source tools/dev-env.sh` antes de `dotnet`.
- **Modelo padrão provisório: Turbo q5.** A escolha final entre Turbo q5 e Large-v3 q5 depende das reuniões reais (ver 03-poc-resultados.md). O app lista os modelos instalados em "Avançado", com a nota honesta de cada um.

## Validação do incremento 1
- 14 testes automatizados passando: 5 de paridade, 5 de normas e 4 de integração com o motor real (fluxo com glossário/2 passadas, cancelamento, arquivo corrompido, nome de arquivo).
- Teste manual pela interface (2026-11-29): um MP4 de 1min22s transcrito em 22 s, com o TXT salvo em UTF-8 com BOM, cabeçalho e `[e?]` marcado.
- Achado no teste manual: rodar o `.exe` sem o .NET instalado mostra "You must install .NET Desktop Runtime". **O pacote final precisa ser autocontido** (o PC corporativo não tem o runtime e não há admin).

## Como compilar e rodar (desenvolvimento)
```bash
source tools/dev-env.sh
dotnet test tests/Transcritor.Core.Tests
dotnet build src/Transcritor.App
DOTNET_ROOT='D:\TranscritorDev\dotnet' /d/TranscritorDev/build/bin/Transcritor.App/Debug/net10.0-windows/Transcritor.exe
```

## Próximos incrementos (propostos, nesta ordem)
1. **Pacote portátil autocontido** (`dotnet publish --self-contained`, com motor, ffmpeg, VAD e 1 modelo) → atualizar o kit corporativo com o app de verdade.
2. ~~Gravação~~ (feito, ver abaixo) (WASAPI: microfone + loopback do dispositivo de saída, em faixas separadas, escrita incremental, pausa/retomar, aviso de consentimento).
3. Checkpoint por trecho (retomar transcrição longa após fechar/desligar).
4. Gerenciador de modelos (download com tamanho informado, importação manual por pendrive, verificação SHA-256).
5. DOCX.

## Incremento 2 — Gravação de reunião
- `Transcritor.Captura/GravadorReuniao.cs` (NAudio.Wasapi 3.3.0, MIT): microfone + loopback do dispositivo de saída (papel "Communications"), em `microfone.wav` e `sistema.wav`.
- `Core/Gravacao`: WAV incremental com cabeçalho atualizado a cada ~2 s, alinhamento por relógio (o loopback não entrega pacotes em silêncio), `gravacao.json`, recuperação de gravações interrompidas.
- Transcrição de uma gravação: as faixas são misturadas (`amix` sem reduzir volume + limitador).

### Testes reais (2026-11-29, headset Fuxi-H7SE como dispositivo em todos os papéis)
| teste | resultado |
|---|---|
| Microfone, usuário lendo ~25 s | média −27,8 dB, pico −8,7 dB, sem saturação; faixas com 40 ms de diferença de duração |
| Áudio do PC (só loopback), 2 frases com intervalo | capturado (pico −4,9 dB); intervalo entre inícios 5,70 s × 5,71 s no disparo → alinhamento correto |
| Transcrição da leitura, sem glossário | WER 12,5% (Turbo q5) / 13,9% (Large-v3 q5); nomes e siglas 3/7 |
| Transcrição da leitura, com glossário (7 termos, todos presentes na fala) | WER 5,6% nos dois; 7/7 |

Ressalvas: leitura curta e limpa; o glossário continha só termos falados (cenário favorável); as 4 divergências restantes se repetem nos dois modelos e podem ser da própria leitura.

### Ainda não testado / pendente
- Microfone e áudio do PC com fala **ao mesmo tempo**; pausar/retomar com áudio real; gravação longa (1–2 h); queda real durante a gravação.
- Eco com caixa de som.
- Se o dispositivo padrão de "comunicações" for diferente do padrão geral, o loopback só pega o primeiro (áudio de navegador/outros apps pode ficar de fora). Avisar ou permitir escolher o dispositivo.
- `WasapiCapture`/`WasapiLoopbackCapture` obsoletas no NAudio 3 → migrar para `WasapiRecorderBuilder`.

## Incremento 3 — Pacote portátil (2026-11-29)
Gerado em `D:\TranscritorDev\pacote\Transcritor-portatil.zip` (1,67 GB; pasta 1,85 GB):
`Transcritor.exe` autocontido (.NET embutido, arquivo único + 5 DLLs nativas do WPF), `motor\` (whisper.cpp + FFmpeg LGPL), `modelos\` (Turbo q5, Large-v3 q5, VAD), `diagnostico\`, `licencas\`, `LEIA-ME.txt`, glossário de exemplo.

Como gerar de novo: `dotnet publish` (linha no cabeçalho de `tools/montar_pacote.py`) e `python tools/montar_pacote.py`.

Problemas encontrados e corrigidos:
1. **Acentos no caminho fechavam o motor** (código 0xC0000409) quando o modelo ou o VAD estavam em pasta como "João\Área de Trabalho". O app e o diagnóstico passaram a rodar o motor dentro da pasta dos modelos, com caminhos relativos. Teste de regressão: `PastasComAcentos_Funcionam`.
2. **Runtime do Visual C++** (`vcruntime140`, `vcruntime140_1`, `msvcp140`, `vcomp140`) é exigido pelo whisper.cpp e não vinha junto; agora vai ao lado do motor. Verificação: `tools/dependencias.py`.
3. Adicionados: `erros.log` para erros inesperados e aviso ao gravar em pasta do OneDrive.

O kit de teste antigo (`kit_teste_corporativo.zip`) está **obsoleto** (tinha os dois problemas acima); o diagnóstico agora vai dentro do pacote.

Validado neste PC (pasta com acentos, sem DOTNET_ROOT e com PATH mínimo): diagnóstico completo (modo auto, sem microfone), abertura do `Transcritor.exe` e transcrição pelo código do app usando só os arquivos do pacote. 22 testes automáticos.
**Não validado:** clique em "Transcrever" no executável empacotado; execução num PC sem o Visual C++ / .NET instalados; PC corporativo (SmartScreen, AppLocker, antivírus).

## Diagnóstico no PC corporativo (2026-11-29)
Windows 11 25H2 (build 26200) · i7-1165G7 (4 núcleos/8 threads, AVX-512) · 15,7 GB · Intel Iris Xe · pacote em `Desktop\Transcritor`.

| item | resultado |
|---|---|
| FFmpeg executa | OK |
| whisper.cpp executa | OK (backend `cascadelake`) |
| Velocidade, Turbo q5 + VAD, 4 threads | 266,9 s para 169 s de áudio = **1,58× o tempo do áudio**; RAM 960 MB |
| Microfone (Realtek) | gravou e transcreveu |
| Teams | `ms-teams.exe` (Teams novo) + 20 processos `msedgewebview2` |
| `Transcritor.exe` | abriu normalmente (relato do usuário); **botões ainda não testados** |

Estimativas para 1 h de áudio nesse PC (extrapoladas de um teste de 3 min; notebook pode reduzir o clock em cargas longas):
- Turbo q5: ~1h35; com glossário (2 passadas) ~3h.
- Large-v3 q5 (1,4–1,9× o Turbo no PC de dev): ~2h15–3h; com glossário ~4h30–6h.

Consequências:
- Risco R1 (executável bloqueado) não se confirmou para o diagnóstico e a abertura do app.
- Build 26200 permite *process loopback* pela versão do Windows; a dúvida com o Teams novo permanece.
- Transcrições de várias horas tornam prioritários: impedir a suspensão do PC durante o processamento e retomar de onde parou (RF3, ainda não implementado).
- Possível ganho futuro com a Iris Xe (Vulkan/OpenVINO): não medido.

## Incremento 4 — Trabalhos longos e segundo plano (2026-11-29 e 30)

Implementado:
- Impede a suspensão automática do PC ao gravar ou transcrever (fechar a tampa ainda suspende).
- Retomada de transcrição interrompida, por etapas salvas em `trabalho\`. Padrão sem glossário: arquivo inteiro
  (sem retomada no meio); opção "Salvar o andamento a cada 5 min" em Avançado; com glossário, sempre em partes.
  Motivo e medições: [05-medicoes-partes-glossario.md](05-medicoes-partes-glossario.md).
- Painel de andamento (porcentagem, tempo decorrido/restante, término previsto) e progresso na barra de tarefas.
- "X" esconde na área de notificação; sair pelo botão direito no ícone. Abrir de novo traz a mesma janela.

Validação:
- 47 testes automatizados aprovados em 2026-11-30, incluindo os que usam o motor real.
- Na tela (29/11, versão de desenvolvimento): painel, "X" durante a transcrição, ícone, texto ao passar o mouse,
  reabertura por clique e instância única.
- Motor do pacote portátil transcreveu 20 s de amostra (30/11).

- Pacote novo descompactado em pasta com acento (30/11): a interface abriu; a caixa "Salvar o andamento" aparece;
  transcrição de 1min40s concluída em 1min36s com os textos novos; "X" e reabertura pelo ícone; nenhuma sobra em
  `trabalho\`.

**Não validado:** botão direito › Sair; ícone vermelho gravando; avisos do Windows (o "Não incomodar" estava ligado);
diálogo de retomada na tela (só testado no serviço); PC corporativo.
