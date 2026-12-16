# LiteBus Sample

This ASP.NET Core sample composes command, query, event, inbox, and outbox modules through the nested builder API. It uses in-memory storage and in-process dispatch through the inbox and outbox processors, so it runs without a database or broker.

Run the application from the repository root:

```bash
dotnet run --project samples/LiteBus.Sample
```

Accept a payment command into the inbox:

```http
POST /payments
Content-Type: application/json

{
  "paymentId": "018f7f65-e73c-7f85-b13a-2f00427a2278",
  "amount": 19.95
}
```

Read the status after the inbox processor handles the command:

```http
GET /payments/018f7f65-e73c-7f85-b13a-2f00427a2278
```

The command handler stages the ledger update and `PaymentProcessed` in the sample unit of work, and the outbox processor publishes that event to `PaymentProcessedHandler`. A payment amount greater than 10000 is denied by `RequireSecondApproverGuard` until a second approver exists. Sending a payment whose identifier the ledger already holds is answered by `SkipAppliedPaymentShortcut` without running the handler again. Each command mediation writes one audit record to the console trail; the status query is audit-exempt.

Apply a batch of payments as one command batch:

```http
POST /batches/payments
Content-Type: application/json

{
  "payments": [
    { "paymentId": "018f7f65-e73c-7f85-b13a-2f00427a2278", "amount": 19.95 },
    { "paymentId": "018f7f65-e73c-7f85-b13a-2f00427a2279", "amount": 0 }
  ]
}
```

Read one batch payment status:

```http
GET /batches/payments/018f7f65-e73c-7f85-b13a-2f00427a2278
```

When a guard or validator stops one entry, the batch rolls back as a whole and nothing in it is applied. The endpoint then returns 422 with the rolled-back result, including the failing index:

```json
{
  "outcome": "Invalid",
  "failedIndex": 1,
  "isCommitted": false,
  "entries": [
    { "index": 0, "command": "ApplyBatchPaymentCommand", "executed": true, "outcome": "Succeeded", "reason": null, "code": null },
    { "index": 1, "command": "ApplyBatchPaymentCommand", "executed": false, "outcome": "Invalid", "reason": "the payment amount must be greater than zero", "code": null }
  ]
}
```

Place an order whose event dispatches immediately after the commit:

```http
POST /immediate-orders
Content-Type: application/json

{
  "orderId": "018f7f65-e73c-7f85-b13a-2f00427a2280",
  "amount": 49.95
}
```

The order commits and its `OrderPlacedImmediately` event dispatches before the endpoint responds, so the endpoint returns 201 Created with the location of the order rather than 202 Accepted. Read the order status afterwards:

```http
GET /immediate-orders/018f7f65-e73c-7f85-b13a-2f00427a2280
```

A non-positive amount is invalid instead of a fault. The endpoint returns 422 and no order is placed:

```json
{
  "orderId": "018f7f65-e73c-7f85-b13a-2f00427a2280",
  "outcome": "Invalid",
  "reason": "the order amount must be greater than zero",
  "code": null,
  "failures": [
    { "message": "the order amount must be greater than zero", "member": "Amount", "code": "AMOUNT_NOT_POSITIVE" }
  ]
}
```

The in-memory ledger and message stores are process-local and do not provide an atomic database transaction. Use the PostgreSQL or Entity Framework Core storage adapters and the matching transactional writer for application state that must commit with an inbox or outbox row. See [Transactional Messaging Writes](https://litebus.io/docs/reliable-messaging/transactional-writes).
