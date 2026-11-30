using System.IO;
using System.Text.Json;

namespace Transcritor.App;

/// <summary>
/// Preferências do usuário. Ficam ao lado do .exe (portátil); se a pasta não permitir escrita,
/// vão para %LOCALAPPDATA%\Transcritor. Nada é enviado para lugar nenhum.
/// </summary>
public sealed class Configuracoes
{
    public string Modelo { get; set; } = "large-v3-turbo-q5_0";
    public string? ArquivoGlossario { get; set; }
    public string? UltimaPastaAbrir { get; set; }
    public string? UltimaPastaSalvar { get; set; }
    public bool UsarTodoProcessador { get; set; }
    /// <summary>Onde as gravações ficam. Padrão: pasta "gravacoes" ao lado do programa (portátil).</summary>
    public string? PastaGravacoes { get; set; }
    public bool AvisoConsentimentoVisto { get; set; }
    public bool AvisoBandejaVisto { get; set; }
    /// <summary>Dividir em partes para poder retomar também sem glossário (troca um pouco de precisão).</summary>
    public bool SalvarPorPartes { get; set; }

    public string PastaGravacoesEfetiva =>
        string.IsNullOrWhiteSpace(PastaGravacoes) ? Path.Combine(AppContext.BaseDirectory, "gravacoes") : PastaGravacoes;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string CaminhoPortatil => Path.Combine(AppContext.BaseDirectory, "configuracoes.json");
    private static string CaminhoLocal => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Transcritor", "configuracoes.json");

    public static Configuracoes Carregar()
    {
        foreach (var c in new[] { CaminhoPortatil, CaminhoLocal })
            try
            {
                if (File.Exists(c)) return JsonSerializer.Deserialize<Configuracoes>(File.ReadAllText(c)) ?? new();
            }
            catch (Exception) { /* arquivo inválido: usa padrões */ }
        return new();
    }

    public void Salvar()
    {
        var texto = JsonSerializer.Serialize(this, Json);
        try { File.WriteAllText(CaminhoPortatil, texto); return; }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CaminhoLocal)!);
            File.WriteAllText(CaminhoLocal, texto);
        }
        catch (Exception) { /* preferências não são críticas */ }
    }
}
