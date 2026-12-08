namespace Conciliador.Dominio.Conciliacoes;

/// <summary>O período da conciliação (spec §4.5): de <see cref="De"/> a <see cref="Ate"/>, datas inclusivas, no máximo 31 dias.</summary>
public readonly record struct Periodo(DateOnly De, DateOnly Ate)
{
    public const int MaximoDeDias = 31;

    /// <summary>Quantos dias o período tem, contando os dois extremos.</summary>
    public int Dias => Ate.DayNumber - De.DayNumber + 1;

    /// <summary>A data cai dentro do período (extremos inclusive)?</summary>
    public bool Contem(DateOnly data) => data >= De && data <= Ate;

    /// <summary>Devolve os erros por campo (<c>ate</c>), com a mensagem em português.</summary>
    public IReadOnlyList<ErroDeValidacao> Validar()
    {
        if (Ate < De)
        {
            return [new("ate", "A data final não pode ser anterior à data inicial.")];
        }

        return Dias > MaximoDeDias
            ? [new("ate", $"O período pode ter no máximo {MaximoDeDias} dias.")]
            : [];
    }
}
