using System.Text.Json;
using Transcritor.Core.Texto;

namespace Transcritor.Core.Tests;

/// <summary>
/// O pós-processador foi validado em Python (bench/). Estes testes garantem que o porte C#
/// produz EXATAMENTE a mesma saída. Fixtures geradas por bench/gerar_fixtures.py.
/// </summary>
public class ParidadePythonTests
{
    private static string Fix(string nome) => Path.Combine(AppContext.BaseDirectory, "Fixtures", nome);

    [Fact]
    public void ChaveFonetica_IgualAoPython()
    {
        var esperado = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Fix("fonetica.json")))!;
        var divergentes = esperado.Where(kv => Fonetica.Chave(kv.Key) != kv.Value)
                                  .Select(kv => $"{kv.Key}: py='{kv.Value}' cs='{Fonetica.Chave(kv.Key)}'").ToList();
        Assert.Empty(divergentes);
    }

    [Fact]
    public void SelecaoDeTermos_IgualAoPython()
    {
        var gl = Glossario.Carregar(Fix("glossario_completo.txt"));
        var segs = PosProcessador.LerJson(Fix("nomes_turbo.json"));
        using var doc = JsonDocument.Parse(File.ReadAllText(Fix("nomes_turbo.json")));
        var texto = string.Join(" ", doc.RootElement.GetProperty("transcription").EnumerateArray()
                                         .Select(s => s.GetProperty("text").GetString()));
        var esperado = JsonSerializer.Deserialize<List<List<JsonElement>>>(File.ReadAllText(Fix("nomes_turbo.selecao.json")))!
                                     .Select(x => (x[0].GetString()!, x[1].GetDouble())).ToList();
        var obtido = gl.Selecionar(texto).Select(t => (t.Termo, t.Similaridade)).ToList();
        Assert.Equal(esperado, obtido);
        Assert.NotEmpty(segs);
    }

    [Theory]
    [InlineData("alucinacao_semvad", false)]
    [InlineData("nomes_turbo", true)]
    [InlineData("densidade_sintetico", false)]
    public void PosProcessador_IgualAoPython(string caso, bool usarGlossario)
    {
        var gl = usarGlossario ? Glossario.Carregar(Fix("glossario_completo.txt")) : null;
        var r = PosProcessador.Processar(Fix($"{caso}.json"), new OpcoesPos(), gl);

        Assert.Equal(File.ReadAllText(Fix($"{caso}.esperado.txt")).ReplaceLineEndings("\n"), r.Texto);
        var registroEsperado = File.ReadAllLines(Fix($"{caso}.registro.txt")).Where(l => l.Length > 0);
        Assert.Equal(registroEsperado, r.Registro);
    }
}
