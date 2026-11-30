namespace Transcritor.Core.Transcricao;

/// <summary>Posição exata da transcrição, para a interface.</summary>
/// <param name="FracaoParte">Quanto o motor já fez da parte atual (0–1), informado por ele.</param>
/// <param name="AudioFeitoNestaSessaoS">Segundos de áudio processados desde que esta execução começou.</param>
/// <param name="AudioRestanteS">Segundos de áudio que ainda faltam processar (somando as passadas).</param>
public sealed record Andamento(
    int Passada, int Passadas, int Parte, int Partes, double FracaoParte,
    double AudioFeitoNestaSessaoS, double AudioRestanteS);

public sealed record Etapa(string Descricao, double Fracao, Andamento? Detalhe = null);

/// <summary>
/// Tempo restante calculado pelo ritmo REAL desta execução (tempo gasto ÷ áudio processado).
/// Só informa depois de observar trabalho suficiente; antes disso prefere não chutar.
/// Partes já prontas (retomada) não entram no ritmo.
/// </summary>
public static class EstimadorTempo
{
    public const double MinimoAudioS = 20;     // áudio processado antes de estimar
    public const double MinimoDecorridoS = 20;

    public static TimeSpan? Restante(TimeSpan decorrido, Andamento a)
    {
        if (decorrido.TotalSeconds < MinimoDecorridoS || a.AudioFeitoNestaSessaoS < MinimoAudioS) return null;
        return TimeSpan.FromSeconds(a.AudioRestanteS * decorrido.TotalSeconds / a.AudioFeitoNestaSessaoS);
    }

    /// <summary>Texto curto e honesto: arredonda para não sugerir precisão que a estimativa não tem.</summary>
    public static string Descrever(TimeSpan t)
    {
        if (t.TotalSeconds < 60) return "menos de 1 min";
        var min = (int)Math.Ceiling(t.TotalMinutes);
        if (min >= 20) min = (int)(Math.Ceiling(min / 5.0) * 5);
        return min < 60 ? $"cerca de {min} min" : $"cerca de {min / 60}h{min % 60:00}";
    }
}
