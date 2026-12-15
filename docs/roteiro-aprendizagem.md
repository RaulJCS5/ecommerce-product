# Roteiro de aprendizagem do EcommerceProduct

## Propósito

Usar este projeto para reaprender o ciclo completo de entrega de software. Quero conseguir implementar uma funcionalidade, testá-la, rever o código num pull request, publicar uma versão e recuperar a aplicação se o deploy falhar.

O primeiro marco é fechar uma versão pequena da loja que funcione de ponta a ponta. A partir desse marco, as próximas funcionalidades passam pelo próprio processo de entrega que estou a aprender.

**Percurso final** · branch de trabalho → pull request → testes → merge para `main` → imagem no GitHub Container Registry → deploy no servidor → verificação pelo subdomínio.

## 1. Fechar a versão funcional

**Objetivo.** Confirmar que a loja, o painel de administração e a base de dados funcionam em conjunto.

- [ ] Arrancar a aplicação localmente e entrar como administrador.
- [ ] Criar um produto de teste com uma unidade em stock.
- [ ] Entrar como cliente e simular um pagamento aprovado. Confirmar que a encomenda fica paga, em preparação e com o stock descontado.
- [ ] Como administrador, marcar a encomenda como expedida e entregue.
- [ ] Fazer uma segunda compra com outro produto e expirar a sessão. Confirmar que a encomenda fica cancelada e que o stock é reposto uma única vez.
- [ ] Verificar que o sistema protege o histórico associado a uma conta, perfil ou produto e que redefinir uma palavra-passe invalida a sessão anterior.
- [ ] Corrigir os problemas que impeçam este percurso e voltar a correr os testes da API e do browser conforme o [README](../README.md).

**O que pratico.** Regras de negócio, permissões, consistência dos dados e regressões entre a interface e a API.

**Critério de passagem.** Consigo repetir os dois percursos e os testes passam. Uso o [diagnóstico técnico](diagnostico.md) para decidir quais as funcionalidades que ficam para uma versão futura. O histórico de movimentos de stock é a próxima funcionalidade que escolheria para praticar a arquitetura atual.

## 2. Integrar a versão em `main`

**Objetivo.** Conseguir rever e integrar uma alteração com origem e resultado identificáveis.

- [ ] Rever o diff de uma branch de trabalho. Incluir código, testes e ficheiros das migrações aplicáveis. Manter a base SQLite com dados locais e as credenciais fora do commit.
- [ ] Se o repositório for ficar público, rever também o histórico Git antes de alterar a visibilidade.
- [ ] Fazer push da branch de trabalho e abrir um pull request para `main`.
- [ ] Escrever no pull request o que mudou, como reproduzir o percurso e que testes correram. Observar o resultado do workflow do GitHub Actions.
- [ ] Configurar a proteção de `main` e exigir os testes, se o plano do GitHub e a visibilidade do repositório o permitirem. Fazer merge com as verificações a passar.

**O que pratico.** Distinguir commit, push, pull request e merge. Os testes no pull request fazem parte da integração contínua. O deploy é um passo posterior que instala a versão num ambiente.

**Critério de passagem.** Consigo identificar em `main` o commit que integrou a primeira versão validada. [Proteção de branches no GitHub](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-protected-branches/about-protected-branches).

## 3. Executar a aplicação com Docker Compose

**Objetivo.** Reproduzir a instalação local e perceber onde ficam os dados quando um contentor é recriado.

- [ ] A partir de `main` atualizada, criar a branch `infra/docker-compose-local` e rever o [Dockerfile existente](../EcommerceProduct/Dockerfile).
- [ ] Preparar um `compose.yaml` com a API, a porta local e um volume para uma base SQLite dedicada a este exercício.
- [ ] Passar a configuração da API no arranque, mantendo segredos e bases locais fora da imagem.
- [ ] Arrancar a aplicação, fazer uma compra simulada, consultar os logs e recriar o contentor conservando o volume.

**O que pratico.** Distinguir imagem, contentor e volume. Inspecionar portas, variáveis de configuração e logs.

**Critério de passagem.** A loja volta a arrancar com a mesma encomenda depois de recriar o contentor. Outra pessoa consegue repetir o exercício a partir das instruções do repositório. [Docker Compose](https://docs.docker.com/compose/intro/compose-application-model/).

## 4. Praticar com PostgreSQL

**Objetivo.** Executar a API e a base de dados como serviços separados.

- [ ] Criar uma nova branch para integrar PostgreSQL através do fornecedor Npgsql para EF Core.
- [ ] Acrescentar um serviço PostgreSQL ao Compose, com volume próprio e acesso pela rede interna. Configurar a ligação da API através de segredos do ambiente.
- [ ] Rever as diferenças do fornecedor e preparar migrações adequadas ao PostgreSQL. Como responsável pelo repositório, crio e aplico as migrações quando o esquema estiver revisto.
- [ ] Validar o percurso de compra numa base limpa. Fazer um backup e restaurá-lo noutra base de teste. Confirmar que a encomenda restaurada pode ser consultada.

**O que pratico.** Redes privadas, strings de ligação, persistência de dados, migrações e recuperação.

**Critério de passagem.** Consigo arrancar API e PostgreSQL, recriar apenas a API mantendo os dados e recuperar uma base a partir de um backup. [Fornecedor Npgsql para EF Core](https://www.npgsql.org/efcore/).

## 5. Fazer o primeiro deploy manual

**Objetivo.** Executar uma versão identificável num servidor Linux e aceder-lhe através de um subdomínio de `dosantos.org`.

- [ ] Preparar o servidor Linux com Docker e Compose. Criar uma configuração própria para o servidor e guardar lá os segredos e os dados de teste.
- [ ] Instalar uma imagem identificada pelo commit e confirmar o arranque, os logs e o estado da aplicação.
- [ ] Usar um subdomínio dedicado, como `ecommerce.dosantos.org`. Configurar a política de Cloudflare Access antes de publicar a rota do Cloudflare Tunnel, para limitar o acesso aos testes.
- [ ] Validar a loja por HTTPS e confirmar que o acesso externo passa pela política de acesso. Manter o PostgreSQL na rede privada.

**O que pratico.** Acesso ao servidor, configuração por ambiente, DNS, HTTPS e diagnóstico de problemas entre o browser e a aplicação.

**Critério de passagem.** Consigo instalar manualmente uma versão, abrir a loja no subdomínio e saber onde consultar os logs. [Cloudflare Tunnel e Access](https://developers.cloudflare.com/cloudflare-one/access-controls/applications/http-apps/self-hosted-public-app/).

## 6. Automatizar a publicação e o deploy

**Objetivo.** Transformar o deploy manual, já compreendido e repetível, num workflow automático.

- [ ] Manter os testes nos pull requests. Após o merge para `main`, fazer build e publicar a imagem no GitHub Container Registry com uma etiqueta identificada pelo SHA do commit.
- [ ] Fazer o servidor obter essa versão e atualizar a API. Configurar credenciais com permissões limitadas e guardar os segredos fora do repositório.
- [ ] Confirmar o estado da aplicação depois da atualização. Registar o commit publicado e conservar a referência à imagem anterior.
- [ ] Ensaiar um rollback. Quando houver mudanças de esquema, verificar a compatibilidade da versão anterior com a base e preparar a recuperação de dados separadamente.

**O que pratico.** Separar integração contínua de deploy contínuo, trabalhar com versões rastreáveis e diagnosticar falhas de entrega.

**Critério de passagem.** Um merge em `main` publica uma imagem identificável e atualiza o servidor. Consigo confirmar o commit que está em execução e repor uma versão compatível se a atualização falhar. [Publicar imagens Docker com GitHub Actions](https://docs.github.com/en/actions/tutorials/publish-packages/publish-docker-images).

## Registo dos exercícios

Para cada fase, guardo quatro coisas no respetivo pull request ou nas notas do projeto.

| O que registar | Exemplo |
|---|---|
| Objetivo | Confirmar que a encomenda sobrevive à recriação do contentor. |
| Configuração e comandos | Ficheiros alterados, versão da imagem e comandos que funcionaram. |
| Resultado verificável | Teste executado, saída esperada ou commit publicado. |
| O que aprendi | Explicar o que falhou, a causa e como confirmei a correção. |
