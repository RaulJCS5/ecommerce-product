# EcommerceProduct

## Objetivo

Construir uma loja simples de operar. Um visitante consulta o catálogo, um cliente gere o próprio perfil e compra, e um administrador gere produtos, stock, encomendas e moderação. O repositório contém a API. A loja e o painel de administração fazem parte da entrega final.

## Estrutura

- `EcommerceProduct/EcommerceProduct.sln` contém a API ASP.NET Core e é o ponto de entrada para compilar a solução.
- `EcommerceProduct/EcommerceProduct.API/Program.cs` configura HTTP, injeção de dependências, autenticação, autorização e EF Core.
- `Controllers/` trata de HTTP, autorização, códigos de estado e DTOs. `Models/` define os contratos da API.
- `Services/` contém os casos de uso e regras de negócio. `Repository/` trata da persistência. `Entities/`, `DbContexts/` e `Migrations/` representam o modelo de dados e a evolução do esquema.
- `EcommerceProduct/Dockerfile` empacota a API. `http_requests/` contém exemplos manuais. O [diagnóstico técnico](docs/diagnostico.md) regista as lacunas e a ordem de implementação.

## Como trabalhar

- Mantém uma aplicação modular e a estrutura atual. Coloca regras partilhadas nos serviços, incluindo as executadas por endpoints de administração. Mantém entidades EF fora das respostas HTTP.
- Preserva os contratos existentes, incluindo JSON Patch e formatos de resposta, salvo quando o trabalho exigir uma alteração. Atualiza OpenAPI, exemplos e clientes afetados quando alterares um contrato.
- Para alterações de esquema, documenta o modelo e as condições para migrar os dados legados. O responsável do repositório cria e aplica as migrações EF Core. Preserva encomendas e linhas históricas. Mantém valores monetários em `decimal`, com moeda e regra de arredondamento explícitas.
- Usa SQLite localmente. Antes de escolher a base de produção, confirma os requisitos de escrita concorrente, persistência, backups e recuperação.
- Executa os comandos a partir da raiz. Usa o SDK .NET 10 LTS e uma versão `10.0.x` de `dotnet-ef` alinhada com os pacotes EF Core.

```bash
dotnet restore EcommerceProduct/EcommerceProduct.sln
dotnet build EcommerceProduct/EcommerceProduct.sln --no-restore
dotnet package list --project EcommerceProduct/EcommerceProduct.sln --vulnerable --include-transitive
dotnet test EcommerceProduct/EcommerceProduct.sln --no-build
```

Antes da suite completa, instala Chromium com o script Playwright referido no README. Ao alterar autenticação, autorização, stock ou pagamentos, cobre as regressões com testes de integração e usa uma base temporária.

## Autenticação e autorização

- Em produção, integra um fornecedor de identidade OIDC/OAuth 2.0 com suporte para contas de clientes. A API valida access tokens com `AddJwtBearer`, HTTPS para metadados, emissor, audiência, assinatura e validade. Liga a identidade externa ao utilizador local por emissor e identificador estável do sujeito. Classes e regras de negócio usam o identificador local.
- Mantém os endpoints privados por omissão. Usa `[AllowAnonymous]` nas leituras públicas do catálogo e nas exceções deliberadas. Usa policies nomeadas para gestão e `IAuthorizationService.AuthorizeAsync` para decisões sobre recursos carregados. A identidade autenticada determina o cliente e a titularidade. O DTO e a rota identificam o recurso pedido.
- Usa `401` para ausência ou falha de autenticação e `403` para falta de permissão. Quando a existência do recurso for privada, aplica `404` de forma consistente. Cobre acesso do titular, de outro cliente, de administrador e de anónimo.
- Mantém o legado de login e tokens locais restrito a desenvolvimento durante a migração. Em produção, o fornecedor gere credenciais, recuperação e MFA. Define a transição de contas antigas antes de ativar a loja e usa credenciais separadas por ambiente.
- Usa User Secrets para desenvolvimento e um gestor de segredos no ambiente de execução. Exclui certificados privados, tokens e bases com dados pessoais do contexto Docker e de novos commits. Se houver credenciais usadas fora do ambiente local em histórico Git, roda-as.

Referências Microsoft: [JWT Bearer](https://learn.microsoft.com/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0), [policies de autorização](https://learn.microsoft.com/aspnet/core/security/authorization/policies?view=aspnetcore-10.0), [autorização por recurso em MVC](https://learn.microsoft.com/aspnet/core/security/authorization/resourcebased?view=aspnetcore-10.0), [gestão de segredos](https://learn.microsoft.com/aspnet/core/security/app-secrets?view=aspnetcore-10.0).

## Critérios de entrega

- O administrador consegue criar e desativar produtos, gerir stock e acompanhar encomendas. O cliente consegue consultar o catálogo, comprar e acompanhar apenas as suas encomendas.
- O checkout calcula preços e disponibilidade no servidor. A encomenda e a alteração de stock são atómicas. Repetir a mesma compra ou notificação de pagamento é seguro. Cancelamento e reembolso respeitam o estado da encomenda.
- Antes de publicar, verifica o fluxo completo em ambiente de teste, incluindo falha de pagamento, stock concorrente, autorização, migração, restauro da base de dados e registos sem segredos nem dados de pagamento.
