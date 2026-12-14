# EcommerceProduct

API ASP.NET Core para gerir produtos, categorias, clientes, encomendas e avaliações. Usa .NET 10 LTS, EF Core e SQLite. O [diagnóstico técnico](docs/diagnostico.md) descreve o que já funciona e o que falta para publicar a loja. O [AGENTS.md](AGENTS.md) reúne as instruções de desenvolvimento.

## Executar localmente

Instala o SDK .NET 10 e o utilitário EF Core. Executa a partir da raiz do repositório, com Bash.

```bash
dotnet tool install --global dotnet-ef --version 10.0.16
dotnet restore EcommerceProduct/EcommerceProduct.sln
cd EcommerceProduct/EcommerceProduct.API
ASPNETCORE_ENVIRONMENT=Development dotnet ef database update --connection 'Data Source=EcommerceProduct.local.db'
ConnectionStrings__ProductDBConnectionString='Data Source=EcommerceProduct.local.db' dotnet run --launch-profile https
```

Consulta as portas no terminal e abre `/swagger` no endereço HTTPS apresentado. Testa pedidos com os exemplos da pasta `http_requests/`.

## Acesso de desenvolvimento

Para experimentar as operações privadas com uma conta local, configura uma chave exclusiva para o ambiente de desenvolvimento. Na pasta da API, com OpenSSL instalado, executa:

```bash
dotnet user-secrets set 'Authentication:SecretForKey' "$(openssl rand -base64 32)"
```

Reinicia a API. Usa `POST /api/authentication/register` para criar uma conta de teste e `POST /api/authentication/login` para obter um token. Usa `Authorization: Bearer <token>` nos pedidos privados ou introduz o token no diálogo **Authorize** do Swagger. O token expira após uma hora. Usa o perfil `Development` apenas localmente.

O acesso privado fora de `Development` depende da integração com o fornecedor de identidade descrita no diagnóstico.
