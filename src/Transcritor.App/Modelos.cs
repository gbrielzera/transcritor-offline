using System.IO;

namespace Transcritor.App;

/// <summary>Modelos conhecidos, com descrição honesta do que se ganha e perde (resultados em docs/03-poc-resultados.md).</summary>
public sealed record InfoModelo(string Nome, string Rotulo, string Nota)
{
    public static readonly InfoModelo[] Conhecidos =
    [
        new("large-v3-turbo-q5_0", "Turbo q5 — rápido e leve (0,5 GB)",
            "WER médio 21,1% no CORAA · ~0,7× a duração do áudio (12 threads) · ~1 GB de RAM · pontuação e parágrafos mais legíveis."),
        new("large-v3-q5_0", "Large-v3 q5 — mais preciso com glossário, mais lento (1,1 GB)",
            "WER médio 19,8% no CORAA (com pós-processamento) · ~1,0× a duração do áudio · ~2,2 GB de RAM · aproveita melhor o glossário, pontua pouco."),
        new("large-v3-turbo", "Turbo completo (1,6 GB)",
            "WER médio 20,4% · ~2 GB de RAM. Sem vantagem clara sobre o Turbo q5 nos testes."),
        new("large-v3", "Large-v3 completo (3,1 GB) — não recomendado",
            "Pior resultado nos testes (22,9% mesmo com pós-processamento), mais alucinações e ~4 GB de RAM."),
    ];

    public override string ToString() => Rotulo;

    public static IReadOnlyList<InfoModelo> Instalados(string pastaModelos) =>
        Conhecidos.Where(m => File.Exists(Path.Combine(pastaModelos, $"ggml-{m.Nome}.bin"))).ToList();
}
