using System.Globalization;

namespace Conciliador.Api.Conciliacoes;

/// <summary>
/// O CSV do Excel brasileiro: campos separados por <c>;</c>, linhas com <c>\r\n</c>, aspas só quando o campo precisa
/// delas. Os números e as datas saem no formato do Excel em português (vírgula decimal, <c>dd/MM/yyyy</c>).
/// </summary>
public static class EscritorDeCsv
{
    private static readonly NumberFormatInfo SemMilhar = new() { NumberDecimalSeparator = ",", NegativeSign = "-" };

    /// <summary>Um valor como o Excel brasileiro soma: <c>1250,00</c> e <c>-1,50</c>.</summary>
    public static string Numero(decimal valor) => valor.ToString("F2", SemMilhar);

    public static string Data(DateOnly data) => data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Para as colunas de texto que vêm de fora: um campo que começaria com <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>,
    /// tabulação ou retorno de carro viraria fórmula no Excel, então ganha um <c>'</c> na frente (OWASP, CSV injection).
    /// As colunas de número e de data não passam por aqui: o <c>-1,50</c> tem de continuar número.
    /// </summary>
    public static string Texto(string? texto) =>
        string.IsNullOrEmpty(texto) ? "" : texto[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + texto : texto;

    /// <summary>Uma linha pronta, com os campos entre aspas (e as aspas dobradas) quando têm <c>;</c>, aspas ou quebra de linha.</summary>
    public static string Linha(params string[] campos) =>
        string.Join(';', campos.Select(Campo)) + "\r\n";

    private static string Campo(string campo) =>
        campo.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? "\"" + campo.Replace("\"", "\"\"") + "\"" : campo;
}
