# Try it out

::: tip In short
This is a guided tour for when NCafe is running. You create a menu, take an order and payment, make the drink and hand it
over. Then you try a decline, a cancel with a refund, a refund that fails, an abandoned cart and a remake. At the end
you do the same order by hand through Swagger.
:::

## Before you start

Start NCafe in one of four ways, then open the web UI:

| How you started it | Open the web UI at |
|---|---|
| [Aspire](/run/aspire) | The `web-ui` endpoint in the Aspire dashboard |
| [Docker Compose](/run/docker) | `http://localhost:5000` |
| [Each piece yourself](/run/standalone), or Docker Compose with Vite | `http://localhost:5173` |
| [Berthy](/run/berthy), on a server | The environment's public address, such as `https://ncafe-dev.skynet.homes` |

The tour assumes empty data. If you played before, [Reset and rebuild data](/operations/reset) shows how to start
clean. The sidebar on the left lists the four stations, **Admin**, **Cashier**, **Barista** and **Pickup**.

This recording shows the main path of the tour:

![NCafe in action: create and edit a product, place and pay for Sam's order, start and complete it in Barista, hand it over at Pickup](/images/ncafe-in-action.gif)

## 1. Make a menu in Admin

1. Click **Admin** in the sidebar. The page is called **Products**, and with no data it says **No products yet**.
2. Click **New product**, or **Create your first product**.
3. In the **Create product** dialog, fill in **Name** `Latte`, **Description** `Espresso and steamed milk` and
   **Price** `4.50`. Click **Create product**. A toast, a short message that pops up in a corner of the page, says
   "Latte created". The row appears in **Menu items**.
4. Create a second product, for example `Flat white` at `4.00`.
5. Try an edit. Click the pencil on the Latte row, change the price, and click **Save changes**. The toast says
   "Latte saved". **Save changes** stays greyed out until you change a field.

The form checks your input before it sends anything. Leave the name empty, or type a price of `0`, and it tells you
what to fix.

## 2. Build and place an order in Cashier

1. Click **Cashier**. The menu shows your products. If it says **No products yet**, wait a moment and reload the page.
   Cashier keeps its own copy of the menu, and that copy arrives by message from Admin.
2. Click **Latte** twice and **Flat white** once. The **Current order** panel shows two lines, a badge with "3 items",
   and the total. Each click is already saved on the server.
3. Use the minus and plus buttons on a line to change a quantity. The bin button asks "Remove Latte?" first.
4. Click **Place order**. The **Place order** dialog asks "Who is this order for?".
5. Type `Sam` in **Customer name** and click **Place order**. Use at least two characters, because Cashier refuses a
   shorter name. A toast says "Order placed for Sam", the cart empties, and the **Take payment** dialog opens.

## 3. Take payment

1. The dialog shows Sam's total and four buttons. Click **Charge $X**, where $X is the total. A toast says "Sam paid $X".
2. Look at the **Orders** list under the menu. Sam's row shows the items, the total, **Paid** and **Placed**.

Now try a card that is declined.

1. Build another order and place it for `Ana`.
2. In **Take payment**, click **Use declining test card**. The dialog stays open and says "Declined: Card declined (test
   card).".
3. Click **Pay later**. Ana's row in **Orders** shows **Payment declined**, the reason in red, and a **Take payment**
   button.
4. Click **Take payment** on Ana's row. The dialog opens again with the decline shown. Click **Charge $X**. The toast
   says "Ana paid $X".

No real money moves. The test cards talk to a fake payment gateway inside Cashier.

## 4. Make the drinks in Barista

Open the Barista page in **two** browser tabs or windows, side by side. Both see the same tickets live.

1. In both tabs, the pill next to the title says **Live**, and a badge says "2 open".
2. Each ticket shows the customer, how long ago the order came in, and the items. Sam's ticket is first because it is
   older.
3. In the first tab, click **Start** on Sam's ticket. Both tabs show a **Preparing** badge, and **Start** disappears.
4. Switch to **Cashier**. Within a few seconds, Sam's row changes from **Placed** to **Preparing**.
5. In the second tab, click **Complete** on Sam's ticket. That tab shows "Sam's order is ready", and the ticket leaves
   both tabs. Sam's Cashier row moves to **Completed**.
6. Click **Complete** on Ana's ticket too. **Start** is optional.

To watch a ticket arrive live, keep a Barista tab open and place a new order in Cashier. The ticket appears without a
reload, with a "New order · {name}" toast.

## 5. Hand over in Pickup

1. Click **Pickup**. Under **Ready for pickup** you see Sam and Ana in large letters, because both orders are completed
   and paid.
2. Click **Hand over** on Sam's card. A toast says "Handed over to Sam", and the card leaves the board.
3. In **Cashier**, Sam's row now says **Handed over**.

Leave Ana on the board for now. You will remake her drink below.

## Try a cancel and a refund

1. Place an order for `Ben` and click **Charge $X**.
2. On Ben's row in **Orders**, click **Cancel**. The dialog asks "Cancel Ben's order?" and says "Barista will drop it.
   $X is refunded to the card.".
3. Click **Cancel order**. **Keep order** would close the dialog and change nothing.
4. The toast says "Ben's order is canceled" with "Refunded $X.". Ben's row shows **Refunded** and **Canceled**.
5. In an open Barista tab, Ben's ticket leaves. A warning says "Ben's order was canceled" with "Stop preparing it.".

Now make the refund fail.

1. Place an order for `Cleo`. In **Take payment**, click **Use refund-failing test card**. The charge works, and the
   toast says "Cleo paid $X".
2. Click **Cancel** on Cleo's row, then **Cancel order**. The toast says "Cleo's order is canceled, but the refund
   failed" with "Refund failed (test card). Retry the refund from the Orders list.".
3. Cleo's row shows **Refund failed**, **Canceled**, the reason in red, and a **Retry refund** button.
4. Click **Retry refund**. This time it works. The toast says "Refunded $X to Cleo", and the row shows **Refunded**.

The fake gateway fails only the first refund of a charge made with that card. That lets you see both outcomes.

## Try canceling a cart before it is placed

1. In **Cashier**, click a product or two. Do not place the order.
2. Under **Current order**, click **Cancel order**. The dialog asks "Cancel this order?" and says how many items will be
   discarded.
3. Click **Cancel order**. A toast says "Order canceled" and the cart empties.

The order never appears in **Orders**, Barista or Pickup. Cashier records it as abandoned.

## Try a remake

A remake asks Barista to make a drink again at no charge. It works on an order that is **Completed** or
**Handed over**.

1. On Ana's row, which is **Completed**, click **Remake**. The dialog asks "Remake Ana's order?" and says "Barista makes
   it again at no charge. It leaves the pickup board until it is ready again.".
2. Click **Remake order**. The toast says "Ana's order is being remade".
3. Ana's row goes back to **Placed**, gains a **Remake** badge and stays **Paid**. Ana leaves the Pickup board.
4. In Barista, Ana's ticket comes back with a **Remake** badge and a "Remake · Ana" toast.
5. Click **Start**, then **Complete**. Ana returns to Pickup. Click **Hand over**.

Remake the same order again and the badge says **Remake 2**. Sam's handed-over order can be remade the same way.

<div class="deeper">

**Go deeper:** [The web UI](/services/web-ui/) explains what each button sends.
[Follow one order](/guide/order-flow) shows what happens behind each step.

</div>

## Try it with Swagger

[Swagger](https://swagger.io/tools/swagger-ui/) is a web page each API serves in development. It lists the endpoints
and lets you send requests from the browser. Here you repeat the tour without the web UI.

| How you started it | Admin | Cashier | Barista |
|---|---|---|---|
| Docker Compose | `http://localhost:5010/swagger` | `http://localhost:5020/swagger` | `http://localhost:5030/swagger` or `5031` |
| The APIs with `dotnet run` | `http://localhost:5010/swagger` | `http://localhost:5020/swagger` | `http://localhost:5030/swagger` |
| Aspire | The API's endpoint in the dashboard, plus `/swagger` | same | same |

Every write to an existing order sends the `version` the last answer gave you. Each answer returns the next one. If you
send an old version, the API answers 409. That is the same rule the screens follow.

1. **Create a product in Admin.** `POST /products` answers `201` with no body.

   ```json
   { "name": "Latte", "description": "Espresso and steamed milk", "price": 4.5 }
   ```

2. **Find the product in Cashier.** `GET /products` on Cashier lists it once Cashier's copy of the menu has it. Copy its
   `id`.
3. **Create an order in Cashier.** `POST /orders` answers `201` with the order's `id` and `version`.

   ```json
   { "createdBy": "swagger" }
   ```

4. **Add items.** `POST /orders/add-item` answers `202` with `{version, name, unitPrice}`. Send the newest `version`
   each time.

   ```json
   { "orderId": "<order id>", "productId": "<product id>", "quantity": 1, "version": 0 }
   ```

5. **Place the order.** `POST /orders/place` answers `202` with `{version, total}`. The name needs at least two
   characters.

   ```json
   { "orderId": "<order id>", "customer": { "name": "Sam" }, "version": 1 }
   ```

6. **Take payment.** `POST /orders/pay` answers `202` with `{version, payment, declineReason}`. Any token is approved
   except `tok_decline`. To try a decline, send `tok_decline` first, then pay again with the returned `version` and
   another token. To try a failed refund later, pay with `tok_refund_fail`.

   ```json
   { "orderId": "<order id>", "paymentToken": "tok_approve", "version": 2 }
   ```

7. **Start it in Barista (optional).** Call `GET /orders` on Barista and find the ticket with the same `id`. Barista
   has its own versions, so use the `version` Barista shows. `POST /orders/started` answers `202` with `{version}`,
   the version to send with Complete.

   ```json
   { "orderId": "<order id>", "version": 0 }
   ```

8. **Complete it in Barista.** `POST /orders/prepared` with the same body shape and the newest Barista `version`. It
   answers `201` with no body.
9. **Finish in Cashier.** Choose one:
   - **Hand it over.** Call `GET /orders/ready`, which lists the order once it is completed and paid. Send its
     `version` to `POST /orders/hand-over` with `{orderId, version}`. The answer is `202` with no body.
   - **Cancel it.** Call `GET /orders` and find the row. Send its `id` as `orderId` and its `version` to
     `POST /orders/cancel`. The answer is `202` with `{version, payment, refundFailureReason}`. If `payment` is
     `RefundFailed`, send the same `orderId` and the `version` from that answer to `POST /orders/refund`.
   - **Leave it Completed**, for the remake in the next step.
10. **Remake it.** Find the row in Cashier's `GET /orders`. Send its `id` as `orderId` and its `version` to
    `POST /orders/remake`. The answer is `202` with `{version, remake}`. The order is Placed again, and Barista's
    `GET /orders` lists it with its `remake` number. Start and complete it as in steps 7 and 8, with the version Barista
    shows.

The version numbers in the examples are only placeholders. Always copy the ones from your own answers.

<div class="deeper">

**Go deeper:** The [Cashier API reference](/reference/cashier), [Admin API reference](/reference/admin) and
[Barista API reference](/reference/barista) list every endpoint and error.

</div>

<div class="deeper">

**Go deeper:** [Break it yourself](/run/break-it) stops parts of NCafe while you use it, and shows how each failure
heals.

</div>
