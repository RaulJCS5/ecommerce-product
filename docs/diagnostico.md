# Diagnóstico e plano de execução

## Arquitetura e estado funcional

A solução tem uma API ASP.NET Core, uma base SQLite com EF Core e uma interface de loja e administração em `wwwroot`. A estrutura Controllers → Services → Repository é suficiente para a primeira versão. A administração e a loja usam o mesmo serviço para atualizar o estado das encomendas.

| Área | O que existe | O que falta para a loja |
| --- | --- | --- |
| Catálogo | Produtos, categorias, SKU, pesquisa, filtros, paginação, stock e URL de imagem | Aplicar a visibilidade pública a produtos e categorias inativos, estabilizar a paginação e decidir como gerir imagens e variantes. |
| Clientes | Conta, perfil de cliente e uma morada simples | Integrar identidade de produção, concluir registo e recuperação, criar gestão de moradas e definir como desativar contas preservando o histórico exigido. |
| Encomendas | Preço unitário gravado, quantidades agregadas por produto, débito de stock atómico, cancelamento e transições partilhadas | Aplicar a migração do modelo e reforçar a preservação de dados históricos quando produtos ou clientes são eliminados. |
| Pagamentos e expedição | Stripe Checkout de teste em EUR, confirmações assinadas e idempotentes, expiração com reposição de stock e estados de expedição | Validar a ligação ao Stripe real em modo de teste. Decidir mercado, portes, impostos, reembolsos e notificações antes de receber pagamentos reais. |
| Avaliações | Limite de uma avaliação verificado em código, moderação e leitura pública | Associar a avaliação a um ID estável do cliente, impor a unicidade na base de dados e decidir se exige compra confirmada. |
| Administração | Dashboard, gestão de catálogo, stock, contas, estados e moderação. Painel para catálogo, stock e encomendas. | Paginar listas com crescimento contínuo e registar alterações sensíveis. |
| Operação | Dockerfile, Swagger, migrações, pedidos HTTP de exemplo, testes de integração e browser e workflow de CI | Implementar health checks, normalizar erros com Problem Details, preparar alojamento, backups e recuperação e remover os endpoints de demonstração. |

## Autenticação e autorização

A implementação original já validava emissor, audiência, assinatura e validade do JWT. A mesma API verificava palavras-passe e emitia tokens simétricos com validade de dois anos. As palavras-passe usavam SHA-256 com salt, o acesso a perfis por ID tinha verificações de titularidade em falta e algumas operações reconheciam o papel de administrador por caminhos diferentes.

O fluxo atual de login local fica em desenvolvimento. Os novos tokens têm uma hora de validade. A API valida o estado e papel atual da conta. O ASP.NET Core Identity fornece o hasher, com atualização do hash legado após login bem-sucedido. Os endpoints privados exigem autenticação por omissão, as operações administrativas usam uma policy comum e os perfis e encomendas usam uma policy que verifica o titular do recurso. A leitura pública de avaliações exige aprovação.

A API tem validação JWT opcional para Microsoft Entra External ID fora de desenvolvimento, com scope delegado e associação externa `(iss, sub)` à conta local. A interface usa o login local de desenvolvimento. As permissões administrativas vêm da conta local. Antes de ativar a integração, regista a API e o cliente, associa contas de teste e valida MFA e o provisionamento administrativo no tenant. [JWT Bearer no ASP.NET Core](https://learn.microsoft.com/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0), [Microsoft Entra External ID](https://learn.microsoft.com/entra/external-id/customers/overview-customers-ciam), [autorização por recurso em MVC](https://learn.microsoft.com/aspnet/core/security/authorization/resourcebased?view=aspnetcore-10.0).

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
