### New Rules

| Rule ID | Category              | Severity | Notes
|---------|-----------------------|----------|----------------------------------------------------
| LB1001  | LiteBus.Handlers      | Error    | Duplicate command handler
| LB1003  | LiteBus.Handlers      | Warning  | Query handler impurity
| LB1004  | LiteBus.Inbox         | Error    | Command with result scheduled to inbox
| LB1005  | LiteBus.Handlers      | Error    | Unsupported open generic handler
| LB1007  | LiteBus.Contracts     | Warning  | Missing message contract registration
| LB1008  | LiteBus.Handlers      | Error    | Missing command handler
| LB1009  | LiteBus.Handlers      | Error    | Missing query handler
| LB1010  | LiteBus.Handlers      | Error    | Duplicate query handler
| LB1011  | LiteBus.Handlers      | Warning  | Orphan handler tag
| LB1012  | LiteBus.Handlers      | Warning  | Duplicate handler across assemblies
| LB1013  | LiteBus.Outbox        | Warning  | Transactional outbox without DbContext
| LB1014  | LiteBus.Configuration | Error    | Processor enabled without dispatcher
| LB1015  | LiteBus.Configuration | Warning  | Transactional storage without interceptor
| LB1016  | LiteBus.Inbox         | Warning  | Transactional inbox without DbContext
| LB1017  | LiteBus.Contracts     | Warning  | Explicit message contract registration recommended
| LB1018  | LiteBus.Auditing      | Warning  | Message states no audit position
| LB1019  | LiteBus.Handlers      | Warning  | Untyped shortcut on a result message
| LB1020  | LiteBus.Declarations  | Warning  | Message states no position on a required declaration
| LB1021  | LiteBus.Declarations  | Warning  | Required declaration type not found
| LB1022  | LiteBus.Handlers      | Warning  | Handler priority inside the LiteBus reserved range
| LB1023  | LiteBus.Handlers      | Warning  | Nested mediation in command handler
| LB1024  | LiteBus.Handlers      | Warning  | External side effect in command handler
| LB1025  | LiteBus.Outbox        | Warning  | Non-transactional outbox in command handler
| LB1026  | LiteBus.Outbox        | Warning  | Transactional outbox context not configured
| LB1027  | LiteBus.Outbox        | Warning  | Subscriber name reused
| LB1028  | LiteBus.Declarations  | Info     | Definition mixes concerns
| LB1029  | LiteBus.Contracts     | Warning  | Durable message type has no contract attribute |
| LB1030  | LiteBus.Contracts     | Warning  | Contract registration disagrees with [MessageContract]
| LB1031  | LiteBus.Outbox        | Warning  | Domain event states no outbox decision
| LB1032  | LiteBus.Handlers      | Warning  | Keyed idempotency declaration for result command omits ReplayResult
| LB1033  | LiteBus.Handlers      | Warning  | Missing context loader
| LB1034  | LiteBus.Handlers      | Warning  | Duplicate context loader
| LB1035  | LiteBus.Handlers      | Warning  | Avoid service locator resolution of LiteBus mediators
| LB1036  | LiteBus.Handlers      | Warning  | Avoid dispatching multiple commands in one message handler
