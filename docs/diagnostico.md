# Diagnóstico e plano de execução

## Arquitetura e estado funcional

A solução tem uma API ASP.NET Core e uma base SQLite com EF Core. A estrutura Controllers → Services → Repository é suficiente para uma loja pequena. O serviço de encomendas concentra parte das regras de negócio, mas o controlador de administração ainda acede diretamente a repositórios e altera estados por um segundo caminho. Centralizar as regras nos serviços permite manter a aplicação num único projeto.

| Área | O que existe | O que falta para a loja |
| --- | --- | --- |
| Catálogo | Produtos, categorias, SKU, pesquisa, filtros, paginação, stock e URL de imagem | Aplicar a visibilidade pública a produtos e categorias inativos, estabilizar a paginação e decidir como gerir imagens e variantes. |
| Clientes | Conta, perfil de cliente e uma morada simples | Integrar identidade de produção, concluir registo e recuperação, criar gestão de moradas e definir como desativar contas preservando o histórico exigido. |
| Encomendas | Criação com preço unitário gravado, listagem, estados e cancelamento | Agregar quantidades por SKU, reservar ou debitar stock na mesma transação que a encomenda, validar transições e guardar os dados da compra de forma histórica. |
| Pagamentos e expedição | Encomenda com total, estado e morada em texto | Implementar checkout, portes, impostos e moeda. Ligar um gateway com checkout alojado, processar confirmações assinadas e idempotentes, gerir reembolsos, expedição e notificações. |
| Avaliações | Limite de uma avaliação verificado em código, moderação e leitura pública | Associar a avaliação a um ID estável do cliente, impor a unicidade na base de dados e decidir se exige compra confirmada. |
| Administração | Dashboard, gestão de catálogo, stock, contas, estados e moderação | Unificar regras com a API de loja, paginar listas com crescimento contínuo e registar alterações sensíveis. Criar uma interface simples para essas tarefas. |
| Operação | Dockerfile, Swagger, migrações e pedidos HTTP de exemplo | Criar testes de integração e CI, implementar health checks, normalizar erros com Problem Details, preparar alojamento, backups e recuperação e remover os endpoints de demonstração. |

## Autenticação e autorização

A implementação original já validava emissor, audiência, assinatura e validade do JWT. A mesma API verificava palavras-passe e emitia tokens simétricos com validade de dois anos. As palavras-passe usavam SHA-256 com salt, o acesso a perfis por ID tinha verificações de titularidade em falta e algumas operações reconheciam o papel de administrador por caminhos diferentes.

O fluxo atual de login local fica em desenvolvimento. Os novos tokens têm uma hora de validade. A API valida o estado e papel atual da conta. O ASP.NET Core Identity fornece o hasher, com atualização do hash legado após login bem-sucedido. Os endpoints privados exigem autenticação por omissão, as operações administrativas usam uma policy comum e os perfis e encomendas usam uma policy que verifica o titular do recurso. A leitura pública de avaliações exige aprovação.

Para produção, escolher o fornecedor de identidade e configurar OIDC/OAuth 2.0 com um cliente de teste. Microsoft Entra External ID é uma opção da Microsoft para contas de consumidores. Registar a API, configurar audiência e scopes, associar cada identidade externa por `(iss, sub)` à conta local e migrar ou reativar contas existentes por um fluxo verificado. Provisionar administradores separadamente, exigir MFA para contas administrativas e testar acesso do titular, de outro cliente, de administrador e de anónimo. A API rejeita tokens do fluxo local em produção enquanto essa integração estiver pendente. [JWT Bearer no ASP.NET Core](https://learn.microsoft.com/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0), [Microsoft Entra External ID](https://learn.microsoft.com/entra/external-id/customers/overview-customers-ciam), [autorização por recurso em MVC](https://learn.microsoft.com/aspnet/core/security/authorization/resourcebased?view=aspnetcore-10.0).

## Ordem de implementação

1. **Base de desenvolvimento e identidade.** Introduzir CI com build, auditoria NuGet e testes de integração. Integrar o fornecedor de identidade, testar a migração de contas e retirar as rotas locais de login após a transição.
2. **Catálogo e inventário.** Fechar as regras de publicação e desativação. Nas encomendas, calcular preços no servidor e fazer atualização condicional de stock numa transação com a criação da encomenda. Testar duas compras concorrentes da última unidade, repetição do pedido e cancelamento. Rever os deletes em cascata e preservar itens vendidos.
3. **Compra e pós-venda.** Criar carrinho e checkout, confirmar morada, moeda e totais, integrar pagamento alojado e implementar estados e transições de pagamento, expedição e reembolso. Testar notificações duplicadas e fora de ordem.
4. **Loja e painel.** Criar a interface pública de pesquisa e compra e uma área de administração para catálogo, stock e encomendas. Validar o percurso desde a publicação do produto até ao pagamento, à expedição e ao acompanhamento pelo cliente.
5. **Publicação.** Testar uma implantação do início ao fim, incluindo migrações, persistência, backups, restauro e monitorização. Definir o mercado inicial, moeda, impostos, política de devolução e informação comercial antes da primeira venda.

## Verificações a automatizar

- Acesso anónimo às leituras públicas. Operações privadas devolvem `401`, um cliente sem papel administrativo recebe `403` e o acesso a perfis ou encomendas de terceiros devolve `404`.
- Avaliações pendentes aparecem na administração e ficam fora das respostas públicas.
- Encomendas com stock insuficiente ou repetidas preservam o stock e os totais. As transições de estado seguem a mesma regra em todos os endpoints.
- Migrações funcionam numa base vazia e numa cópia da versão anterior. A eliminação ou desativação de produtos e clientes preserva o histórico de vendas.
