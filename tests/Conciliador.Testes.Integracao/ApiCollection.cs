namespace Conciliador.Testes.Integracao;

/// <summary>Os testes da coleção dividem uma API e um banco só (um container por execução).</summary>
[CollectionDefinition(Nome)]
public class ApiCollection : ICollectionFixture<FabricaDaApi>
{
    public const string Nome = "Api";
}
