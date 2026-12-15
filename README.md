# EcommerceProduct

O seed de catálogo e os cenários do checkout simulado estão documentados em [docs/dados-demonstracao.md](docs/dados-demonstracao.md).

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

Consulta as portas no terminal. Abre `/` para veres a loja e `/swagger` para testares a API. A conta administrativa abre o painel de catálogo, stock e encomendas na loja. A pasta `http_requests/` tem exemplos de pedidos.

## Acesso de desenvolvimento

Para experimentar as operações privadas com uma conta local, configura uma chave exclusiva para o ambiente de desenvolvimento. Na pasta da API, com OpenSSL instalado, executa:

```bash
dotnet user-secrets set 'Authentication:SecretForKey' "$(openssl rand -base64 32)"
```

Reinicia a API. Usa `POST /api/authentication/register` para criar uma conta de teste e `POST /api/authentication/login` para obter um token. Usa `Authorization: Bearer <token>` nos pedidos privados ou introduz o token no diálogo **Authorize** do Swagger. O token expira após uma hora. Usa o perfil `Development` apenas localmente.

Em desenvolvimento, a loja aceita o login local e disponibiliza um simulador de pagamento.

## Administração da loja

Entra com uma conta com o papel `Admin` e abre **Administração** no topo da loja.

- **Utilizadores e perfis** permite pesquisar contas, editar contactos, alterar papéis, desativar e reativar contas e editar moradas. A eliminação de uma conta ou perfil exige que não existam encomendas associadas. Se houver histórico, desativa a conta para o preservar.
- **Palavras-passe locais** podem ser redefinidas por um administrador em desenvolvimento. A nova palavra-passe gerada é apresentada uma vez e os tokens locais anteriores deixam de ser aceites. Qualquer utilizador autenticado pode alterar a sua própria palavra-passe em **A tua conta**, indicando a atual. Com Entra, a recuperação de acesso é gerida pelo fornecedor de identidade.
- **Encomendas** permite pesquisar por número ou cliente, filtrar por estado, consultar artigos, atualizar detalhes antes da expedição e acompanhar a preparação e entrega. O painel pode cancelar encomendas pendentes com pagamento simulado e repor o stock. A eliminação física está disponível em desenvolvimento para encomendas de teste já canceladas e sem pagamento confirmado.
- **Produtos e stock** permite pesquisar por nome ou SKU, criar categorias e produtos e editar preço, stock e visibilidade. Os produtos com histórico de encomendas podem ser desativados. **Avaliações** permite publicar ou eliminar avaliações pendentes.

## Histórico de stock

Em **Administração → Produtos e stock**, abre **Histórico** no produto. Consulta o saldo inicial, o stock atual e os movimentos por data, motivo, utilizador e referência da encomenda. Podes filtrar por tipo ou pesquisar pela nota, pelo utilizador ou pela encomenda.

**Ajustar stock** permite corrigir a quantidade e acrescentar uma nota de inventário. A API grava o saldo e o movimento na mesma transação e pede que atualizes o histórico se o stock tiver mudado desde que abriste o ajuste.

- A criação de um produto com stock regista uma entrada inicial. A compra regista a reserva e o cancelamento regista a reposição quando aplicável.
- Para os produtos existentes, o saldo anterior ao primeiro movimento é o ponto de partida. O histórico passa a acompanhar as alterações efetuadas através da aplicação a partir desta versão.
- Desativa os produtos com histórico para os retirar do catálogo e conservar os movimentos. A referência da encomenda fica visível no histórico mesmo após a eliminação de uma encomenda de teste cancelada.

## Alterações de esquema a aplicar pelo responsável da base

Antes de arrancar esta versão sobre uma base existente, prepara e aplica a tua migração para o modelo atual. O código espera a coluna `Orders.StockDebited` e as tabelas para `ExternalIdentity` e `CheckoutPayment`. As encomendas anteriores ao débito de stock têm de ficar com `StockDebited = false`. Só as encomendas em que o checkout debitou stock na mesma transação devem ficar marcadas como debitadas.

Se já aplicaste a migração de checkout e identidade, a próxima alteração é a tabela `StockMovements`, com saldo antes e depois, motivo e referências ao produto, à encomenda e ao utilizador. A partir de `EcommerceProduct/EcommerceProduct.API`:

```bash
ASPNETCORE_ENVIRONMENT=Development dotnet ef migrations add AddStockMovements
ASPNETCORE_ENVIRONMENT=Development dotnet ef database update --connection 'Data Source=EcommerceProduct.db'
```

Usa no `--connection` o ficheiro SQLite com que vais arrancar a loja. Mantém o stock atual dos produtos existentes como ponto de partida.

## Testes

```bash
dotnet build EcommerceProduct/EcommerceProduct.sln
dotnet test EcommerceProduct/EcommerceProduct.sln --no-build --filter 'Category!=Browser'
pwsh EcommerceProduct/EcommerceProduct.API.Tests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test EcommerceProduct/EcommerceProduct.sln --no-build --filter 'Category=Browser'
```

Os testes criam o esquema com `EnsureCreatedAsync` apenas em ficheiros SQLite descartáveis. O GitHub Actions instala Chromium para testar também a compra e a edição de stock no browser.

## Pagamento simulado

Em `Development`, quando o Stripe não está configurado, a loja usa automaticamente o simulador. Se já tiveres o Stripe configurado, podes selecionar o simulador com `Checkout__SimulatorEnabled=true` no arranque da aplicação. O simulador funciona na própria loja, sem credenciais de pagamento.

1. Cria um produto com uma unidade em stock, entra como cliente e escolhe **Simular pagamento**. A encomenda fica pendente e essa unidade fica reservada.
2. Escolhe **Recusar pagamento** para testar uma tentativa recusada. A encomenda fica pendente e podes repetir o pagamento na mesma sessão.
3. Escolhe **Aprovar pagamento**. A encomenda fica **Paga** e **Em preparação**. O stock mantém-se a zero.
4. Numa segunda encomenda, escolhe **Expirar sessão**. A encomenda fica **Cancelada** e a unidade é reposta uma vez. Uma sessão pendente também expira ao fim de uma hora com a aplicação em execução.

Se voltares à loja durante a simulação, podes abrir a mesma sessão em **As tuas encomendas → Retomar pagamento**. O simulador usa o preço calculado pelo servidor e as mesmas regras de stock e estado do checkout. Só o titular da encomenda pode resolver a sessão de teste. A API desativa a simulação fora de `Development`.

## Stripe Checkout de teste (opcional)

Configura `Stripe:SecretKey` com uma chave de teste, `Stripe:WebhookSecret` com o segredo do endpoint e `Stripe:ReturnBaseUrl` com a origem da loja, por exemplo `http://localhost:5080`. Guarda os segredos locais em User Secrets. O checkout alojado está limitado ao modo de teste, em EUR. Os portes, impostos e reembolsos ficam fora deste fluxo.

Com a API em execução e o Stripe CLI autenticado no ambiente de teste, encaminha os eventos para a API e usa o segredo emitido pelo CLI como `Stripe:WebhookSecret`. Confirma que a versão da API dos eventos coincide com a versão usada pelo SDK Stripe do projeto, para que o SDK possa validar e ler os objetos do webhook.

```bash
stripe listen --events checkout.session.completed,checkout.session.expired,checkout.session.async_payment_succeeded,checkout.session.async_payment_failed --forward-to http://localhost:5080/api/checkout/stripe/webhook
```

Na loja, adiciona um produto ao carrinho, entra com uma conta de cliente e segue para pagamento. Confirma o estado em **As tuas encomendas** após o webhook. Em Swagger, envia `POST /api/checkout` com um UUID no cabeçalho `Idempotency-Key`. Reutiliza a mesma chave e os mesmos dados se repetires o pedido. Um retorno do browser, por si só, não confirma pagamento.

Para validar o percurso no sandbox, usa dois produtos de teste com uma unidade cada.

1. Compra o primeiro com um [cartão de teste](https://docs.stripe.com/testing#cards). Confirma que o Stripe CLI recebeu `checkout.session.completed` com resposta `204`, que a encomenda aparece como **Paga** e **Em preparação** e que o stock ficou a zero.
2. Abre o checkout do segundo produto e deixa a sessão por pagar. Copia o identificador `cs_test_…` da sessão criada por esta encomenda e expira-a através da API de teste. Confirma a entrega de `checkout.session.expired` com resposta `204`, a encomenda **Cancelada** e a reposição de uma unidade. [Expiração de uma sessão Stripe Checkout](https://docs.stripe.com/api/checkout/sessions/expire).

```bash
stripe post /v1/checkout/sessions/cs_test_SUBSTITUIR/expire
```

Se uma falha de ligação deixar uma encomenda sem sessão registada, repete o mesmo pedido enquanto a sessão ainda pode ser aberta. Se essa janela fechar, confirma o estado no painel do Stripe antes de corrigir a reserva. Um pagamento confirmado depois de uma expiração local exige reconciliação.

Referências [Stripe Checkout](https://docs.stripe.com/checkout/fulfillment) e [verificação de webhooks](https://docs.stripe.com/webhooks/signature).

## Microsoft Entra External ID opcional

Para validar access tokens na API fora de `Development`, configura `Entra:Authority` com a autoridade HTTPS do tenant externo, `Entra:Audience` com a audiência da API e `Entra:Scope` com o scope delegado, por exemplo `access_as_user`. Regista o cliente e a API no tenant, atribui o scope ao cliente e usa um access token enviado por `Authorization: Bearer`. O login local continua disponível para experimentar a loja em desenvolvimento.

Antes de permitir o acesso de uma conta externa, um operador autorizado deve verificar a posse da conta local existente e da identidade externa. Regista no modelo `ExternalIdentity` o emissor e o sujeito do token de acesso validado para esta API, juntamente com o ID local aprovado. Os papéis e a titularidade vêm da conta local. Valida primeiro a associação com contas de teste e provisiona administradores pelo processo administrativo existente.

Referências [Microsoft Entra External ID](https://learn.microsoft.com/entra/external-id/customers/overview-customers-ciam) e [JWT Bearer no ASP.NET Core](https://learn.microsoft.com/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0).

Run APP 
ecommerce-product/EcommerceProduct/EcommerceProduct.API$ 

ASPNETCORE_ENVIRONMENT=Development Checkout__SimulatorEnabled=true   dotnet run --no-launch-profile -- --urls http://localhost:5080
