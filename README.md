# Transcritor

Aplicativo para Windows que **grava reuniões** e **transcreve áudio ou vídeo em português**, inteiramente no seu
computador. Gratuito, sem conta, sem enviar nada para a internet e sem precisar de administrador.

> **Versão inicial, em testes.** Transcrever arquivos funciona nos testes feitos; a gravação de reuniões teve pouca
> validação. Veja [o que ainda não foi testado](#o-que-ainda-não-foi-testado).

## Baixar e usar

1. Baixe `Transcritor-portatil.zip` (cerca de 1,7 GB) em [Releases](../../releases).
2. Descompacte a pasta inteira, de preferência fora do OneDrive.
3. Abra `Transcritor.exe`. O programa não tem assinatura digital, então o Windows pode exibir um alerta. Em
   computador de empresa, confira antes se isso é permitido.
4. Clique em **Abrir arquivo** (ou arraste para a janela) e depois em **Transcrever**. Salve em TXT.

Mais detalhes no `LEIA-ME.txt` incluído no pacote ([kit/LEIA-ME.txt](kit/LEIA-ME.txt)).

Requisitos: Windows 10 ou 11 de 64 bits. Roda só no processador; foram usados PCs com 16 GB de RAM.

## Recursos

- Importa MP4, MP3, M4A, WAV, FLAC, OGG e outros; o original nunca é modificado.
- Grava o microfone e o áudio do computador em faixas separadas.
- Glossário de nomes, siglas e termos (segunda passada).
- Palavras de baixa confiança marcadas como `[palavra?]`; um horário por parágrafo.
- Roda em segundo plano com prioridade baixa, mostra o andamento e fica na área de notificação.
- Opção de salvar o andamento para retomar uma transcrição interrompida.

**Grave somente com o consentimento dos participantes**, seguindo a LGPD e as regras da sua organização.

## O que esperar

Com [whisper.cpp](https://github.com/ggml-org/whisper.cpp) e o modelo Whisper Large-v3 Turbo quantizado:

- Em ~20 min de fala espontânea difícil (base CORAA), cerca de **18% a 21% das palavras** saíram erradas.
- Em uma leitura curta e limpa: 12,5% sem glossário e 5,6% com glossário (7 termos, todos falados).
- Num notebook i7 de 11ª geração, a **estimativa** é de ~1h35 por hora de áudio (o dobro com glossário), extrapolada
  de um teste de 3 minutos.

- Na primeira reunião real (~10 min) a versão 0.1.0 perdeu quase toda a pontuação; a 0.2.0 corrige isso e os
  acentos dos termos do glossário ([medição](docs/06-pontuacao-e-acentos.md)).

Confira sempre nomes e números. Os métodos e as limitações das medições estão em [docs/](docs/).

## O que ainda não foi testado

- Reunião longa gravada; você e outra pessoa falando ao mesmo tempo; pausa com áudio real; eco com caixa de som.
- Sair pelo menu do ícone, ícone de gravação e avisos do Windows.
- Os botões do aplicativo num computador corporativo.

Não há separação de quem falou nem exportação em DOCX.

## Para desenvolver

C# / .NET 10 (WPF). O código está em `src/`, os testes em `tests/` e as ferramentas de medição (Python) em `bench/`.
Os caminhos de desenvolvimento apontam para `D:\TranscritorDev` (motor, modelos e FFmpeg): ajuste
`tools/dev-env.sh`, `Directory.Build.props` e `src/Transcritor.App/caminhos.dev.json` para o seu ambiente. Os testes
que dependem do motor não fazem nada quando ele não está presente.

O pacote portátil é montado com `dotnet publish` seguido de `tools/montar_pacote.py`.

## Componentes de terceiros

O pacote inclui, cada um com sua licença na pasta `licencas`:

| Componente | Licença |
|---|---|
| whisper.cpp | MIT |
| Modelos Whisper (OpenAI), convertidos para ggml | MIT |
| Silero VAD | MIT |
| NAudio | MIT |
| .NET | MIT |
| FFmpeg (compilação LGPL de [BtbN](https://github.com/BtbN/FFmpeg-Builds), usado como programa separado) | LGPL |
| Runtime do Microsoft Visual C++ | termos da Microsoft |

O código deste repositório ainda não tem uma licença definida.
