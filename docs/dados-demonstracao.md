# Dados de demonstração

O catálogo de demonstração só é carregado quando a aplicação está em `Development` e a opção `DemoData:SeedOnStartup` está ativa. Não é necessária uma migration.

Na raiz do repositório, executa:

```bash
DemoData__SeedOnStartup=true ASPNETCORE_ENVIRONMENT=Development dotnet run --project EcommerceProduct/EcommerceProduct.API
```

O seed acrescenta quatro categorias e doze produtos com o prefixo `DEMO-` no SKU. Pode ser executado novamente: ignora categorias com o mesmo nome e produtos com o mesmo SKU, sem alterar nomes, preços, stock ou dados existentes. Produtos novos recebem o movimento de stock inicial através do serviço normal de produtos. A opção tem efeito apenas em `Development`; não ativa o seed em produção.

Os stocks incluem produtos sem unidades (`DEMO-TEC-003`), com uma unidade (`DEMO-TEC-002`, `DEMO-DES-003`) e com várias unidades. Isto permite experimentar indisponibilidade, esgotamento de stock e compras normais.

## Simular pagamentos

O seed não cria encomendas artificiais nem associa compras a uma conta existente. Para gerar simulações, inicia sessão na loja com uma conta cliente e compra os produtos de demonstração. No diálogo **Pagamento de teste**, escolhe:

- **Aprovar pagamento** para criar uma encomenda em preparação e confirmar a baixa de stock.
- **Recusar pagamento** para verificar a recusa e tentar novamente sem criar uma encomenda paga.
- **Expirar sessão** para cancelar a encomenda e confirmar a reposição do stock.

Confirma as encomendas no painel de administração e o histórico de movimentos na página do produto. Uma compra cancelada/expirada e a respetiva reposição ficam registadas segundo as regras normais da aplicação.

Para voltar a consultar os dados existentes, inicia a aplicação normalmente, sem `DemoData__SeedOnStartup=true`.
