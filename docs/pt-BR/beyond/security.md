# Segurança num sistema de verdade

::: tip Em resumo
O NCafe não tem login, de propósito. Seus serviços dividem um único login no RabbitMQ e um no Redis, e o KurrentDB não
tem nenhum. Esta página explica o que um NCafe de verdade acrescentaria: usuários e papéis no gateway, uma identidade
por serviço, armazenamentos que deixam cada serviço mexer só nos próprios dados, criptografia em toda conexão e um
cuidado de verdade com os segredos. Ela também mostra duas coisas que o NCafe já faz bem: ele nunca vê um número de
cartão, e seus eventos são uma trilha de auditoria.
:::

## Um café sem trancas {#a-cafe-with-no-locks}

Imagine um café onde qualquer um que entra pode passar para trás do balcão, abrir o caixa e mudar o quadro do cardápio.
Esse é o NCafe hoje.

Um café de verdade dá ao caixa a chave da gaveta, deixa só a gerente mudar os preços e tranca o estoque. A segurança de
software funciona do mesmo jeito. Primeiro você descobre quem está pedindo, o que se chama **autenticação**. Depois
decide o que essa pessoa pode fazer, o que se chama **autorização**.

## Por que o NCafe não tem login {#why-ncafe-has-no-login}

[O que é o NCafe?](/pt-BR/guide/what-is-ncafe#what-ncafe-is-not) diz isso com todas as letras: qualquer um que consiga
abrir as páginas pode usar todas as telas. Um login acrescentaria muito código, um provedor de identidade para manter e
usuários de teste para administrar, e não ensinaria nada sobre eventos, mensagens ou projeções. O resto desta página é o
que seria preciso para acrescentá-lo.

## Quem está chamando: login no gateway {#who-is-calling-login-at-the-gateway}

O caminho mais comum hoje é o [OpenID Connect](https://openid.net/developers/how-connect-works/), um padrão construído
sobre o OAuth 2.0. O NCafe não guardaria senhas. Um **provedor de identidade**, como o Microsoft Entra ID, o Keycloak ou
o Auth0, confere a senha da pessoa e entrega à web UI um **token de acesso**. É um dado assinado, muitas vezes um
[JSON Web Token](https://jwt.io/introduction), que diz quem a pessoa é e quais papéis ela tem. A web UI o envia em cada
requisição num cabeçalho `Authorization: Bearer`.

Os papéis seguem os trabalhos do café:

| Papel | Pode usar |
|---|---|
| `cashier` | `/cashier/...`, que cobre pedidos, pagamentos e o quadro Pickup |
| `barista` | `/barista/...` |
| `admin` | `/admin/...`, o cardápio |

O [gateway](/pt-BR/services/gateway) é o lugar natural para conferir o token, porque toda requisição passa por ele. O
YARP, a biblioteca com que ele é feito, consegue exigir uma política de autorização em cada rota. As APIs também devem
conferir o token, para que uma requisição que chegue a uma API sem passar pelo gateway não seja aceita só porque chegou.

Um detalhe importa para o quadro do Barista. Um navegador não consegue acrescentar cabeçalhos a um WebSocket, então o
SignalR envia o token no endereço, como `access_token`. Os servidores precisam manter esse endereço fora dos seus logs.

::: details Para ir mais fundo: CORS não é uma tranca
O gateway só permite a origem da web UI, como explica o [Gateway](/pt-BR/services/gateway#cors-which-pages-may-call-the-gateway).
Isso impede que outra página, num navegador, leia as respostas do NCafe. Não impede ninguém que chame o gateway com
`curl` ou com um script, porque só os navegadores aplicam CORS. Sem login, o gateway responde a todo mundo.
:::

## Uma identidade por serviço {#one-identity-per-service}

Os serviços também precisam de identidade. Os serviços do NCafe nunca chamam uns aos outros por HTTP, então a
identidade de um serviço é o usuário com que ele entra no RabbitMQ, no KurrentDB e no Redis.

Hoje todos os serviços entram com o mesmo usuário. No [Kedgr](/pt-BR/run/kedgr), é o usuário `ncafe` do RabbitMQ e a
única `REDIS_PASSWORD`. O KurrentDB roda sem usuário nenhum. Um bug no worker do Admin, ou um atacante dentro dele,
poderia ler e mudar todos os pedidos.

Um sistema de verdade dá a cada serviço, e muitas vezes a cada API e a cada worker separadamente, seu próprio usuário,
só com os direitos que o trabalho dele exige. Esse é o
[princípio do menor privilégio](https://en.wikipedia.org/wiki/Principle_of_least_privilege).

## Menor privilégio nos armazenamentos {#least-privilege-in-the-stores}

Cada armazenamento tem seu jeito de limitar um usuário.

**RabbitMQ.** As [permissões](https://www.rabbitmq.com/docs/access-control) de um usuário são três expressões regulares
por virtual host: quais exchanges e filas ele pode **configurar** (configure: criar e apagar), em quais pode **escrever**
(write) e de quais pode **ler** (read). Publicar exige write na exchange. Consumir exige read na fila. Fazer o binding
de uma fila exige write na fila e read na exchange. Um usuário do Cashier receberia:

| Direito | Nomes |
|---|---|
| configure | suas próprias filas, `cashier-service.*` |
| write | sua exchange `cashier`, e suas próprias filas para o binding |
| read | suas próprias filas, e as exchanges `admin` e `barista` a que ele se liga |

Assim o Cashier nunca conseguiria publicar como o Barista nem ler as filas do Barista. Hoje cada consumidor também
declara a exchange de quem envia, para que qualquer lado possa iniciar primeiro. Com usuários limitados, um operador
criaria as exchanges antes.

**Redis.** As [ACLs](https://redis.io/docs/latest/operate/oss_and_stack/management/security/acl/) dão a cada usuário um
conjunto de comandos e de padrões de chave permitidos. O usuário do Cashier receberia `~cashier:*`, e assim não
conseguiria ler `barista:baristaOrder`. A Barista API também precisa dos seus canais do SignalR, que começam com
`barista`.

**KurrentDB.** Ele tem [usuários e ACLs por stream](https://docs.kurrent.io/server/v26.0/security/user-authorization.html)
que dizem quem pode ler, escrever e apagar cada stream. As ACLs simples são definidas stream a stream, e regras por
prefixo de stream, como todos os streams `order-`, exigem as stream policies do KurrentDB, que são licenciadas. Streams de
categoria como `$ce-order` são streams de sistema, que por padrão só administradores leem, então o usuário de cada worker
precisa de permissão de leitura no seu.

## A regra de integração, garantida {#the-integration-rule-enforced}

A [regra de integração](/pt-BR/concepts/microservices#the-integration-rule) do NCafe diz que um serviço lê e escreve só os
próprios streams e as próprias chaves no Redis, e que tudo entre serviços é uma mensagem no RabbitMQ. Hoje nada fora do
código garante isso. A revisão de código e a configuração do prefixo de chave mantêm os serviços separados. Nada no
broker, no Redis ou no KurrentDB recusaria um serviço que quebrasse a regra.

Com um usuário por serviço e os direitos acima, os armazenamentos garantiriam a regra. Um erro falharia com um erro de
acesso, em vez de acoplar dois serviços sem ninguém perceber.

## Criptografia em toda conexão {#encryption-on-every-connection}

O [TLS](https://en.wikipedia.org/wiki/Transport_Layer_Security) criptografa uma conexão e prova que o servidor é quem
diz ser. No Kedgr, os visitantes chegam ao NCafe por HTTPS através de um Cloudflare Tunnel. Dentro do servidor, todas as
outras conexões são texto puro: o KurrentDB roda com `KURRENTDB_INSECURE` e a connection string diz `tls=false`, o
RabbitMQ usa `amqp://`, não `amqps://`, e o Redis não tem TLS. Só a rede privada do Docker as protege.

Um sistema de verdade liga o TLS em tudo, para que um programa que entre na rede não consiga ler nem falsificar o
tráfego. Com **TLS mútuo** (mutual TLS), cada serviço também prova sua própria identidade com um certificado.

## Segredos {#secrets}

Um **segredo** é um valor que dá acesso, como uma senha ou uma chave de API. O NCafe guarda os seus de três jeitos:

- O Aspire cria as senhas do RabbitMQ e do Redis e as salva nos user secrets do AppHost, como explica
  [Rode com o Aspire](/pt-BR/run/aspire#data-and-passwords).
- O Kedgr as gera ou pede e as passa para os apps como variáveis de ambiente.
- O `infrastructure-compose.yaml` e o `appsettings.json` de cada serviço que usa o RabbitMQ contêm `myuser` e
  `mypassword`, no repositório. Isso só serve na sua própria máquina.

Um sistema de verdade guarda os segredos num cofre feito para isso, como o Azure Key Vault ou o HashiCorp Vault, dá a
cada serviço os seus, troca-os com frequência fixa e nunca coloca um no repositório.

## Entrada de dados e tokens de pagamento {#input-and-payment-tokens}

Toda API confere o que recebe. JSON quebrado e campos obrigatórios faltando recebem `400 Bad Request`, e o domínio
recusa valores que quebram suas regras, como mostra [APIs HTTP](/pt-BR/concepts/http-apis#missing-or-broken-request-data).
Um token de pagamento, por exemplo, precisa estar presente e ter no máximo 100 caracteres.

O NCafe nunca vê um número de cartão. A maquininha transforma o cartão num [token de pagamento](/pt-BR/services/cashier/payment),
e só o token passa pelo NCafe. O Cashier o guarda em `OrderChargeRequested`, para que uma nova tentativa envie o mesmo
token. Um café que lida com números de cartão por conta própria precisa cumprir o
[PCI DSS](https://www.pcisecuritystandards.org/), um conjunto rígido de regras de segurança para cartões. Usar tokens
deixa quase tudo isso com a empresa de pagamento.

## Uma trilha de auditoria de graça {#an-audit-trail-for-free}

Uma **trilha de auditoria** é um registro de quem mudou o quê e quando. Com [event sourcing](/pt-BR/concepts/event-sourcing),
o NCafe já guarda cada mudança como um evento que nunca é editado. Dá para ver quando um preço mudou, quando um pedido
foi cancelado e quando um reembolso falhou.

O que falta é o "quem". Sem login, não há ninguém para registrar. Um NCafe de verdade colocaria o id do usuário nos
metadados de cada evento, ao lado dos ids de trace que o cliente do KurrentDB já escreve ali.

## O que o NCafe acrescentaria primeiro {#what-ncafe-would-add-first}

1. Um usuário por serviço no RabbitMQ, no Redis e no KurrentDB, para que os armazenamentos garantam a regra de
   integração.
2. Login por um provedor de identidade, com os papéis conferidos no gateway e de novo em cada API.
3. TLS em toda conexão com os armazenamentos, e os segredos num cofre de segredos.
4. O id do usuário nos metadados de cada evento.

<div class="deeper">

**Para ir mais fundo:** [Microsserviços](/pt-BR/concepts/microservices#the-integration-rule) explica a regra de
integração, e [Publique com o Kedgr](/pt-BR/run/kedgr) mostra como os armazenamentos e suas senhas são montados num
servidor.

</div>

## Saiba mais {#learn-more}

- OpenID Foundation, [How OpenID Connect works](https://openid.net/developers/how-connect-works/)
- OWASP, [Top Ten](https://owasp.org/www-project-top-ten/)
- RabbitMQ, [Authentication, authorisation, access control](https://www.rabbitmq.com/docs/access-control)
- Redis, [ACL](https://redis.io/docs/latest/operate/oss_and_stack/management/security/acl/)
- Microsoft, [Overview of ASP.NET Core authentication](https://learn.microsoft.com/aspnet/core/security/authentication/)
