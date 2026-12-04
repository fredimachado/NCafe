# Mude um contrato de mensagem

::: tip Em resumo
Toda mensagem entre os serviços do NCafe tem um pact, um arquivo versionado no repositório que registra o que o serviço
que recebe precisa. Quando você muda uma mensagem, muda o pact dela no mesmo commit, na ordem certa, para que nenhum
serviço receba uma mensagem que não consegue ler. Esta página traz a ordem, os comandos e os passos para mensagens
novas e para novos pares de serviços.
:::

Se pacts, consumidores e provedores são novidade para você, leia [testes de contrato](/pt-BR/concepts/contract-testing)
primeiro. Em resumo, o **consumidor** recebe uma mensagem e o **provedor** a envia. Cada lado declara a sua própria
cópia do record da mensagem. O pact em [`contracts/pacts`](https://github.com/fredimachado/NCafe/tree/main/contracts/pacts)
fixa o que o consumidor lê, e um teste em cada lado confere isso.

| Arquivo de pact | Consumidor e seu projeto de teste | Provedor e seu projeto de teste |
|---|---|---|
| `Barista-Cashier.json` | Barista, `src/Barista/NCafe.Barista.Api.Tests` | Cashier, `src/Cashier/NCafe.Cashier.Api.Tests` |
| `Cashier-Admin.json` | Cashier, `src/Cashier/NCafe.Cashier.Api.Tests` | Admin, `src/Admin/NCafe.Admin.Api.Tests` |
| `Cashier-Barista.json` | Cashier, `src/Cashier/NCafe.Cashier.Api.Tests` | Barista, `src/Barista/NCafe.Barista.Api.Tests` |

## Quem muda primeiro {#who-changes-first}

Admin, Cashier e Barista são publicados como imagens Docker separadas, por [workflows de CI](/pt-BR/contributing/ci)
separados. Por um tempo, uma versão antiga de um lado pode rodar junto com uma versão nova do outro, e uma fila ainda
pode ter mensagens que o provedor antigo enviou. Então uma mudança em uma mensagem tem que funcionar nas duas ordens.
Duas regras resolvem isso:

- **Provedor primeiro** quando o consumidor passa a ler um campo. O provedor começa a enviar o campo. Campos extras não
  quebram o pact, então os testes do provedor continuam passando. Depois o consumidor adiciona o campo ao seu record e
  atualiza o pact.
- **Consumidor primeiro** quando some um campo que o consumidor lê. O consumidor para de ler o campo e atualiza o pact.
  Depois o provedor para de enviá-lo. Em uma renomeação, o provedor pode, em vez disso, enviar o nome antigo e o novo
  lado a lado até o consumidor passar para o novo.

| Mudança | Ordem |
|---|---|
| O consumidor precisa de um campo novo | Provedor, depois consumidor |
| O provedor remove ou renomeia um campo que o consumidor lê | Consumidor, depois provedor, ou o provedor envia os dois nomes por um tempo |
| O provedor adiciona um campo que ninguém lê | Só o provedor. O pact não muda. |
| O consumidor para de ler um campo | Só o consumidor. Atualize o pact. |

Faça commit do record da mensagem alterado e do arquivo de pact alterado juntos.

## Atualize um pact depois de mudar o consumidor {#update-a-pact-after-changing-the-consumer}

1. Mude o record do consumidor na pasta `Domain/Messages` dele e, se precisar, o handler.
2. Rode os testes do consumidor. Se as expectativas mudaram, o teste do consumidor falha com:

   ```text
   The consumer's expectations changed: <path>/contracts/pacts/Cashier-Admin.json no longer matches. Run the consumer tests with --environment NCAFE_UPDATE_CONTRACTS=true, run the provider tests, and commit the file.
   ```

3. Rode os testes do consumidor de novo com `NCAFE_UPDATE_CONTRACTS=true`. Aí o teste do consumidor copia o pact que
   gerou por cima do arquivo versionado, em vez de comparar os dois.
4. Rode os testes do provedor. Eles verificam o provedor contra o pact novo. Se falharem em um campo novo, o provedor
   tem que enviar esse campo primeiro (veja acima).
5. Confira a mudança com `git diff contracts/pacts` e depois faça commit do record e do pact.

Rode estes comandos na raiz do repositório. Eles são iguais no Bash e no PowerShell:

```sh
# Barista-Cashier.json: Barista é o consumidor
dotnet test src/Barista/NCafe.Barista.Api.Tests --environment NCAFE_UPDATE_CONTRACTS=true
dotnet test src/Cashier/NCafe.Cashier.Api.Tests

# Cashier-Admin.json e Cashier-Barista.json: Cashier é o consumidor
dotnet test src/Cashier/NCafe.Cashier.Api.Tests --environment NCAFE_UPDATE_CONTRACTS=true
dotnet test src/Admin/NCafe.Admin.Api.Tests
dotnet test src/Barista/NCafe.Barista.Api.Tests
```

`--environment` define a variável só para o processo de teste daquela execução. Ela nunca fica definida no seu shell,
então uma execução seguinte volta a comparar com o arquivo. A flag afeta só os testes do consumidor. Os testes do
provedor sempre leem o arquivo versionado.

::: tip Rode só os testes de contrato
Os testes de contrato ficam na pasta `Contracts` de cada projeto, então um filtro pelo namespace separa esses testes:

```sh
dotnet test src/Cashier/NCafe.Cashier.Api.Tests --filter "FullyQualifiedName~Contracts"
```
:::

## Mude um provedor {#change-a-provider}

Mude o record do provedor ou o mapper do outbox dele e depois rode os testes do provedor. Eles conferem a publicação
real do provedor contra o pact versionado:

```sh
dotnet test src/Admin/NCafe.Admin.Api.Tests
```

Se a verificação falhar, a sua mudança quebraria um consumidor. Mude o consumidor primeiro, ou continue enviando o
campo antigo junto com o novo.

## Adicione uma mensagem entre dois serviços que já conversam {#add-a-message-between-two-services-that-already-talk}

Digamos que o Cashier queira enviar uma mensagem nova para o Barista. Os passos são os mesmos para qualquer par.

1. No provedor, adicione o record da mensagem à pasta `Domain/Messages` dele e mapeie o evento para ela no mapper do
   outbox do provedor, por exemplo `CashierOutboxMapper`.
2. No consumidor, adicione a cópia dele do record à pasta `Domain/Messages` dele, com a exchange do provedor em
   `[Message("cashier")]`. Trate a mensagem na classe de assinante do consumidor e assine a mensagem no `Program.cs` da
   API do consumidor, junto das outras chamadas `Subscribe<...>`.
3. No teste do consumidor do par, adicione uma expectativa para a mensagem nova com uma descrição nova, como
   `"an order ... message"`. Os testes do Cashier usam `MessageExpectations.Expect<T>(...)`. O teste do Barista escreve
   o bloco `pact.ExpectsToReceive(...)` por inteiro. Confira se o handler enviou o comando certo.
4. No teste do provedor do par, publique um exemplo por `PublishCapture.PublishAsync` e adicione um cenário com
   exatamente a mesma descrição:
   `.Add("an order ... message", builder => Scenario(builder, published))`. A descrição é o que liga os dois lados.
5. Atualize o pact com `NCAFE_UPDATE_CONTRACTS=true` no consumidor, rode os testes do provedor e faça commit.

::: details Para ir mais fundo: declare as interações na ordem das descrições
Todo teste de consumidor declara as suas interações em ordem alfabética de descrição. O PactNet 5.0.1 grava o arquivo
de pact depois de cada interação, mesclando com o arquivo que gravou antes, e essa mesclagem espera as duas listas
ordenadas por descrição. Fora de ordem, ele pode gravar uma interação duas vezes. Declaradas como placed, canceled,
remake, o teste do Barista gravou "an order canceled message" duas vezes no `Barista-Cashier.json`. Agora o
`PactFiles.MatchCommitted` falha quando um pact gerado lista uma interação duas vezes, e diz para corrigir a ordem. O
bug é o [pact-reference#550](https://github.com/pact-foundation/pact-reference/issues/550), corrigido em uma versão do
pact_models mais nova do que a que vem com o PactNet 5.0.1.
:::

## Adicione um novo par de serviços {#add-a-new-pair-of-services}

Quando dois serviços começam a conversar pela primeira vez, configure os dois projetos de teste e depois escreva os
dois testes.

1. Nos dois projetos `*.Api.Tests`, referencie o PactNet, aponte as run settings para `contracts/contracts.runsettings`
   e compile junto os dois arquivos compartilhados. Copie estas linhas de um projeto existente, como o
   [`NCafe.Admin.Api.Tests.csproj`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Api.Tests/NCafe.Admin.Api.Tests.csproj):

   ```xml
   <PropertyGroup>
     <RunSettingsFilePath>$(MSBuildProjectDirectory)/../../../contracts/contracts.runsettings</RunSettingsFilePath>
   </PropertyGroup>

   <ItemGroup>
     <PackageReference Include="PactNet" />
   </ItemGroup>

   <ItemGroup>
     <Compile Include="..\..\..\contracts\PactFiles.cs" Link="Contracts\PactFiles.cs" />
     <Compile Include="..\..\..\contracts\RepositoryFiles.cs" Link="Contracts\RepositoryFiles.cs" />
   </ItemGroup>
   ```

2. O `PactFiles.cs` usa tipos internal de `NCafe.Infrastructure`, como `RabbitMqPublisher`. Se um projeto de teste for
   novo, adicione uma linha `InternalsVisibleTo` para ele no
   [`NCafe.Infrastructure.csproj`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/NCafe.Infrastructure.csproj).
   Essa linha deixa o projeto citado usar os tipos internal. O `PactFiles.cs` também precisa de FakeItEasy, Shouldly e
   xUnit, que todo projeto de teste de API já referencia.
3. Escreva o teste do consumidor na pasta `Contracts` do consumidor. Comece com
   `PactFiles.RequireUsageTrackingDisabled()`, monte o pact com
   `Pact.V4("<Consumer>", "<Provider>", config).WithMessageInteractions()` em uma pasta temporária e termine com
   `PactFiles.MatchCommitted(...)` contra `PactFiles.Committed("<Consumer>", "<Provider>")`.
4. Escreva o teste do provedor na pasta `Contracts` do provedor. Capture cada mensagem com
   `PublishCapture.PublishAsync(RepositoryFiles.WorkerSettings("<Provider>"), ...)`, para que a exchange venha do
   `appsettings.json` do worker do provedor. Faça a verificação dentro de `PactFiles.VerifyExclusively(...)`, chame
   `WithHttpEndpoint` antes de `WithMessages` e leia o pact com `WithFileSource(PactFiles.Committed(...))`.
5. Rode os testes do consumidor com `NCAFE_UPDATE_CONTRACTS=true` para criar o arquivo. Sem a flag, a primeira execução
   falha com "No committed contract at ...".
6. Garanta que os workflows dos dois serviços listem `contracts/**` nos seus `paths`, como faz o
   [`admin-api.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/admin-api.yml). Assim, uma
   mudança no pact roda os testes dos dois lados.

As classes existentes são o melhor modelo. Copie o formato de
[`AdminContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api.Tests/Contracts/AdminContractTests.cs)
para um consumidor e de
[`CashierContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Api.Tests/Contracts/CashierContractTests.cs)
no Admin para um provedor.

## Quando a CI roda os testes de contrato {#when-ci-runs-the-contract-tests}

CI, sigla em inglês para [integração contínua](/pt-BR/contributing/ci), é o conjunto de verificações que o GitHub roda
nos pull requests e nos pushes na `main`. Ela roda os testes de contrato nos dois casos:

- Em um pull request para a `main`, o [`pr.yml`](/pt-BR/contributing/ci) roda todos os testes da solução, incluindo os
  testes de contrato. Ele pula pull requests que mudam só arquivos `.md`, `.gitignore` ou `.gitattributes`.
- Em um push na `main`, `admin-api.yml`, `cashier-api.yml` e `barista-api.yml` listam `contracts/**` nos seus `paths`.
  Por isso, uma mudança em um pact roda os testes dos três serviços. `gateway.yml` e `web-ui.yml` não listam, porque
  nenhum dos dois envia nem recebe mensagens.

## `PACT_DO_NOT_TRACK` {#pact-do-not-track}

O PactNet roda uma biblioteca nativa do Pact que envia dados de uso anônimos, a menos que a variável de ambiente
`PACT_DO_NOT_TRACK` seja `true`. O [`contracts/contracts.runsettings`](https://github.com/fredimachado/NCafe/blob/main/contracts/contracts.runsettings)
define essa variável no processo de teste antes de ele começar, e cada projeto de teste de contrato aponta
`RunSettingsFilePath` para esse arquivo. Um [arquivo .runsettings](https://learn.microsoft.com/visualstudio/test/configure-unit-tests-by-using-a-dot-runsettings-file)
é um arquivo de configurações que o `dotnet test` e as IDEs leem antes de rodar os testes.

Todo teste de contrato confere a variável antes de chamar o PactNet. Se ela estiver faltando, o teste falha com:

```text
Set PACT_DO_NOT_TRACK=true in the test host with contracts/contracts.runsettings before calling PactNet.
```

Corrija adicionando a linha `RunSettingsFilePath` ao projeto de teste.

## O mutex do verificador {#the-verifier-mutex}

Uma verificação de provedor sobe um pequeno servidor HTTP dentro do teste, e o PactNet 5.0.1 escolhe a porta antes de
abri-la. Quando os três projetos de teste de API rodam ao mesmo tempo, dois deles podem escolher a mesma porta. Por
isso, toda verificação de provedor roda dentro de `PactFiles.VerifyExclusively`, que segura um
[mutex](https://learn.microsoft.com/dotnet/standard/threading/mutexes) nomeado, `Global\NCafe.PactMessageVerifier`. Um
mutex é uma trava que só um processo pode segurar por vez, então as verificações se revezam.

- Ele espera até dois minutos. Depois disso, falha com "Timed out after 00:02:00 waiting for the Pact message
  verifier mutex."
- Se o processo que segurava o mutex morreu, o próximo assume o mutex.
- Ele solta o mutex quando a verificação termina, mesmo que ela tenha falhado.

Todo teste de provedor novo também tem que chamar `PactFiles.VerifyExclusively`.

<div class="deeper">

**Para ir mais fundo:** [Solução de problemas](/pt-BR/operations/troubleshooting#pact-tests-fight-over-a-port) cobre o
erro de porta e o timeout do mutex. Os helpers ficam em
[`contracts/PactFiles.cs`](https://github.com/fredimachado/NCafe/blob/main/contracts/PactFiles.cs).

</div>
