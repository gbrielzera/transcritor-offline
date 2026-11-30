# Benchmark / prova de conceito (ferramenta de desenvolvimento)

Tudo pesado fica em `D:\TranscritorDev` (nunca no SSD C:):

| Pasta | Conteúdo |
|---|---|
| `tools\whisper\Release` | whisper.cpp b5907 (build oficial CPU x64) |
| `tools\ffmpeg\...\bin` | FFmpeg 8.1 LGPL (shared) |
| `models` | modelos ggml + VAD Silero v6.2.0 |
| `venv` | Python só para benchmark (`jiwer`) |
| `amostras` | áudios de teste e gabaritos |
| `bench\runs` | resultados (um diretório por áudio/configuração) |

## Transcrever
```powershell
D:\TranscritorDev\venv\Scripts\python.exe bench\transcrever.py "D:\TranscritorDev\amostras\reuniao.mp4" --modelo large-v3-turbo-q5_0 --vad
```
Opções: `--inicio 600 --duracao 300` (recortar trecho), `--threads N`, `--beam N`, `--prompt-arquivo glossario.txt`, `--prioridade-normal`.
Roda em prioridade **baixa** por padrão. Grava `saida.txt`, `saida.json` (com tokens/probabilidades) e `metricas.json` (tempo, RAM de pico, CPU).

## Pós-processar (TXT final)
```powershell
D:\TranscritorDev\venv\Scripts\python.exe bench\pos_processar.py runs\...\saida.json --limiar 0.40
```
Gera `saida_final.txt` (parágrafos, `[hh:mm:ss]`, `[palavra?]`) e `saida_removidos.txt` (fantasmas/repetições removidos, com horário).

## Comparar vários modelos
```powershell
D:\TranscritorDev\venv\Scripts\python.exe bench\matriz.py AUDIO --gabarito GAB.txt --termos termos.txt --sem-vad-tambem
```

## Convenção do gabarito (importante para WER justo)
- Números, valores e datas **em algarismos**, como o Whisper escreve: "2 milhões e 300 mil reais", "15/03", "R$ 1.200".
  (No 1º teste, "dois milhões e trezentos" × "2 milhões e 300" contou 2 erros falsos.)
- Siglas em maiúsculas como são usadas na empresa (SAP, TI, OS).
- Hesitações ("é…", "hã") não entram; palavras repetidas de fato entram.
- Trecho que nem você entende ouvindo: `[inaudível]` (excluído do cálculo).

## Avaliar
```powershell
D:\TranscritorDev\venv\Scripts\python.exe bench\avaliar.py gabarito.txt runs\...\saida.txt runs\...\saida.txt --termos termos.txt
```
