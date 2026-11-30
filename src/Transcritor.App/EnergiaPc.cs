using System.Runtime.InteropServices;

namespace Transcritor.App;

/// <summary>
/// Impede que o Windows SUSPENDA o computador por inatividade enquanto grava ou transcreve (a tela pode apagar).
/// Não impede a suspensão ao fechar a tampa ou ao mandar suspender; em notebooks com "espera moderna" e na
/// bateria, o Windows pode ignorar o pedido depois de um tempo: manter na tomada em trabalhos longos.
/// Deve ser chamado sempre pela mesma thread (a da interface).
/// </summary>
public static class EnergiaPc
{
    private const uint Continuo = 0x80000000, SistemaNecessario = 0x00000001;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint estado);

    private static int _pedidos;

    public static void ImpedirSuspensao()
    {
        if (_pedidos++ == 0) SetThreadExecutionState(Continuo | SistemaNecessario);
    }

    public static void Liberar()
    {
        if (_pedidos > 0 && --_pedidos == 0) SetThreadExecutionState(Continuo);
    }
}
