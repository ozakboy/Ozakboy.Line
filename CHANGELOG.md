# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.6.3] - 2026-12-13

Documentation only. Two README examples did not compile as written or invited a wrong type. No code, error code,
signature or MCP tool name changed.

僅文件修正。README 有兩處範例照抄會編譯失敗,或容易讓人傳錯型別。程式碼、錯誤代碼、方法簽章與 MCP 工具名稱都沒有變。

### Fixed

- **README — the `AddLineLogin` example now lists its `using` directives.** The example calls `AddLineLogin` and uses
  `LineBotPrompt`. Without `using Ozakboy.Line.AspNetCore;` and `using Ozakboy.Line.Login;`, it fails to compile. Both
  the English and the Traditional Chinese README now include them.
  **README — `AddLineLogin` 範例補上 `using`。** 範例呼叫 `AddLineLogin` 並使用 `LineBotPrompt`;缺少
  `using Ozakboy.Line.AspNetCore;` 與 `using Ozakboy.Line.Login;` 會編譯失敗。中英兩份 README 都已補上。
- **README — the `RetryKey` examples now say `jobId` is a `Guid`.** `LinePushOptions.RetryKey` is a `Guid?`. The three
  examples (push, narrowcast and `MulticastManyAsync`) now state the type, so a reader does not pass a string.
  **README — `RetryKey` 範例標明 `jobId` 為 `Guid`。** `LinePushOptions.RetryKey` 的型別是 `Guid?`;推播、
  narrowcast 與 `MulticastManyAsync` 三處範例都註明型別,避免讀者傳入字串。

## [0.6.2] - 2026-12-12

Telling "LINE refused it" from "outcome unknown" after an MCP outbox approval, so a host can settle push quota
correctly. Existing error codes, categories, method signatures and MCP tool names are unchanged; every new member is
additive.

核准 MCP 待發項目之後,區分「LINE 明確拒收」與「結果不明」,讓宿主能正確結算推播額度。既有的錯誤代碼、分類、方法簽章與
MCP 工具名稱都沒有變;所有新成員都是新增的。

### Added

- **`Ozakboy.Line.Mcp` — `LineMcpOutboxItem.ErrorCode` and `HttpStatus`.** On a failed item, `ErrorCode` is the error's
  code verbatim (for example `line.api.error`) and `HttpStatus` is the HTTP status LINE answered with (null when no
  response was received). Both are null for sent, pending, rejected and cancelled items and for failures written by
  older versions. Every place that writes `Failed` fills them: both approval flows, the direct-mode send and LIFF tools,
  and the reclaimed stuck approvals. The existing `Error` text is unchanged. They are persisted as `errorCode` and
  `httpStatus` (omitted when null); an older JSON file without the keys reads as null.
  **`Ozakboy.Line.Mcp` — `LineMcpOutboxItem.ErrorCode` 與 `HttpStatus`。** 失敗的項目上,`ErrorCode` 是錯誤代碼原樣
  (例如 `line.api.error`),`HttpStatus` 是 LINE 回應的 HTTP 狀態碼(沒收到回應為 null)。已送出、待審、退回、取消的項目與
  舊版寫下的失敗都是 null。所有寫入 `Failed` 的地方都會填:兩條核准流程、直接模式的送出與 LIFF 工具、被回收的卡住核准。
  既有的 `Error` 文字不變。JSON 鍵為 `errorCode` / `httpStatus`(null 不寫出);沒有這兩個鍵的舊檔讀入為 null。
- **`Ozakboy.Line.Mcp` — `LineMcpOutboxFailure`.** `IsDefinitelyNotSent(LineMcpOutboxItem)` and
  `IsDefinitelyNotSent(Result<LineMcpOutboxItem>)`, for a host to decide `CommitAsync(reservation, counted: ...)` after
  `ApproveAndSendAsync`. Pending, rejected and cancelled items were never sent (`true`); sent and approved ones are not
  (`false`); a failed item is judged by `ErrorCode` / `HttpStatus` with the same rule the push quota guard uses (HTTP
  4xx other than 408 and 429, or a local failure with no status: `line.not_configured`, `line.validation.*`, plus
  `line.mcp.image_fetch_failed`). A failed item with a null `ErrorCode` (old data) is `false`, and so is an
  interrupted one. A rich menu replacement has several steps, so any status LINE answered with is `false`. For a
  `Result`: a not-found carrying the `SentButNotRecorded` flag is `false`; not-found, invalid-status and
  `line.validation.*` (it failed before approval) are `true`; anything else is `false`.
  **`Ozakboy.Line.Mcp` — `LineMcpOutboxFailure`。** `IsDefinitelyNotSent(LineMcpOutboxItem)` 與
  `IsDefinitelyNotSent(Result<LineMcpOutboxItem>)`,給宿主在 `ApproveAndSendAsync` 之後決定
  `CommitAsync(reservation, counted: ...)`。待審、退回、取消從未送出(`true`);已送出與核准中不是(`false`);失敗的項目依
  `ErrorCode` / `HttpStatus` 判斷,規則與推播額度守門員相同(HTTP 4xx 但排除 408 與 429,或沒有狀態碼的本地失敗:
  `line.not_configured`、`line.validation.*`,另加 `line.mcp.image_fetch_failed`)。`ErrorCode` 為 null 的失敗(舊資料)與
  中斷的項目都是 `false`。圖文選單替換是多步驟,LINE 回過任何狀態都是 `false`。對 `Result`:帶 `SentButNotRecorded`
  旗標的找不到項目為 `false`;找不到項目、狀態不允許與 `line.validation.*`(核准前就失敗)為 `true`;其餘為 `false`。
- **`Ozakboy.Line` — `LineErrorCodes.McpOutboxSendInterrupted` (`line.mcp.outbox_send_interrupted`).** Written to
  `ErrorCode` when a send threw or was interrupted and the outcome is unknown. It never appears on a `Result` (the
  exception is rethrown as is) and is never treated as definitely not sent.
  **`Ozakboy.Line` — `LineErrorCodes.McpOutboxSendInterrupted`(`line.mcp.outbox_send_interrupted`)。** 送出途中擲例外或被
  中斷、結果不明時寫進 `ErrorCode`。它不會出現在任何 `Result` 上(例外照原樣重擲),也永遠不算確定沒送出。
- **`Ozakboy.Line.Mcp` — `LineMcpOutboxErrorDataKeys.SentButNotRecorded` (`"sentButNotRecorded"`).** The not-found error of
  an item that was sent but could not be recorded at the end now carries it in `Error.Data` as `true` (read it with
  `TryGetBoolean`). The code stays `line.mcp.outbox_not_found`.
  **`Ozakboy.Line.Mcp` — `LineMcpOutboxErrorDataKeys.SentButNotRecorded`(`"sentButNotRecorded"`)。** 已送出、但收尾時找不到
  項目而無法記錄的那個「找不到」錯誤,現在在 `Error.Data` 帶這個鍵(值 `true`,用 `TryGetBoolean` 讀)。代碼仍是
  `line.mcp.outbox_not_found`。

### Changed

- **A send that throws is recorded on the spot.** `ApproveAndSendAsync` (both the atomic and the 0.6.0-style flow)
  now, when the send throws (cancellation included), records the item as `Failed` with `Error` =
  `LineMcpOutboxErrors.Interrupted` and `ErrorCode` = `line.mcp.outbox_send_interrupted` (using
  `CancellationToken.None`, and only while the item is still `Approved` in the atomic flow), then rethrows the original
  exception. If recording fails too, one Warning (item id only, never a userId) is logged and the original exception is
  still the one rethrown. Previously the item waited at `Approved` until the 10-minute reclamation. The direct-mode
  send and LIFF tools likewise write a `Failed` record before rethrowing, and a reclaimed stuck approval gets the same
  `ErrorCode`.
  **送出擲例外時當場記錄。** `ApproveAndSendAsync`(原子與 0.6.0 風格兩條流程)在送出擲例外(含取消)時,改為當場把項目記成
  `Failed`(`Error` 為 `LineMcpOutboxErrors.Interrupted`、`ErrorCode` 為 `line.mcp.outbox_send_interrupted`;用
  `CancellationToken.None`,原子流程且僅當仍為 `Approved`),再重擲原例外。記錄本身也失敗時只記一行 Warning(只含項目 id,
  不含 userId),重擲的仍是原例外。原本項目會停在 `Approved` 等 10 分鐘後被回收。直接模式的送出與 LIFF 工具同樣先補寫一筆
  `Failed` 紀錄再重擲;被回收的卡住核准也會填同一個 `ErrorCode`。
- **The push quota guard shares one rule.** The "known not sent" decision (HTTP 4xx other than 408 and 429, or a local
  failure) now lives in one internal rule used by both the guard's wrappers and `LineMcpOutboxFailure`; the guard's
  behaviour is unchanged.
  **推播額度守門員改用共用規則。** 「確定沒送出」的判斷(HTTP 4xx 但排除 408 與 429,或本地失敗)收進一份 internal 規則,
  守門員的包裝與 `LineMcpOutboxFailure` 共用;守門員的行為不變。

### Notes

- Treat a failed item whose `ErrorCode` is null (written before 0.6.2) as "outcome unknown" and count it as sent. 0.6.2 之前
  寫下、`ErrorCode` 為 null 的失敗項目請保守當成「結果不明」記成已送。
- Erasure (`RedactRecipientAsync`) leaves `ErrorCode` and `HttpStatus` alone (they carry no userId) and still masks the
  `Error` text. 抹除不動這兩欄(不含 userId),`Error` 文字照舊被遮蔽。

## [0.6.1] - 2026-12-11

Erasing a deleted member from the MCP outbox, and a fix for concurrent approvals. Existing error codes, categories,
method signatures and MCP tool names are unchanged; every new member is additive.

刪除會員時從 MCP 待發佇列抹除他,以及並發核准的修正。既有的錯誤代碼、分類、方法簽章與 MCP 工具名稱都沒有變;所有新成員都是新增的。

### Added

- **`Ozakboy.Line.Mcp` — `ILineMcpOutboxService.RedactRecipientAsync(userId)`.** For a host to call after it deletes a
  member. Over **every** outbox item: a pending push to that user is cancelled (`Status = Canceled`, `DecidedAt` = now,
  `Error` = `LineMcpOutboxRedaction.CanceledReason`); the user is removed from every multicast's `userIds`, and a pending
  multicast left with nobody is cancelled the same way (one that still has others stays pending); items in any other
  status are only masked and keep their status. In addition, every occurrence of the userId in an item's payload string
  values, `Summary` and `Error` — LINE error messages and message text can carry it — is replaced with
  `LineMcpOutboxRedaction.RedactedValue` (`"redacted"`). The payload is re-serialised through `JsonNode` and every other
  field stays as it was; a payload that cannot be parsed as JSON (broken JSON, or duplicate property names) gets an
  ordinal replacement on its raw string instead, so nothing is left in the file. The result is
  `LineMcpOutboxRedactResult { CanceledCount, RedactedCount, RemovedFromMulticastCount, UnparsableCount }`, where
  `RedactedCount` is the number of items with any field rewritten and `UnparsableCount` the number of those rewritten by
  the raw-string fallback. It is idempotent (a second call answers all zeros and does not write), writes the file once,
  never throws for an expected failure, and logs counts only, never the userId. **It does not reclaim stuck approvals**
  (that happens only at the approval entry), so an unknown person always answers all zeros and writes nothing.
  **Guarantee**: every approval, MCP-tool proposal write and direct send that had started before it returns has finished
  and been erased, and after it returns no existing record is sent to the original recipient; approvals, proposals and
  direct sends arriving meanwhile queue behind it. **New proposals and direct sends for a member already deleted must be
  blocked by the host.** It is **not** an MCP tool. A blank `userId`, or one that is not `U` plus 32 lowercase hexadecimal
  characters, is the new `line.mcp.outbox_invalid_recipient`; a service whose store does not support atomic operations (or
  a custom service that does not override the new default interface member) answers the new
  `line.mcp.outbox_redact_unsupported` — a `Validation` category that means the store's capability is unsupported, not
  that the input was wrong.
  **`Ozakboy.Line.Mcp` — `ILineMcpOutboxService.RedactRecipientAsync(userId)`。** 給宿主在刪除會員之後呼叫。對**每一筆**
  待發項目:待審的單人推播若收件人是該人,取消(`Status = Canceled`、`DecidedAt` 為現在、`Error` 為
  `LineMcpOutboxRedaction.CanceledReason`);所有群發的 `userIds` 都移除該人,待審的群發移除後變空同樣取消(仍有他人則維持
  待審);其他狀態只遮蔽、狀態不動。此外,所有項目的內容 JSON 字串值、`Summary` 與 `Error` 裡出現的該 userId(LINE 的錯誤
  訊息與訊息文字可能夾帶它)一律換成 `LineMcpOutboxRedaction.RedactedValue`(`"redacted"`)。內容以 `JsonNode` 重新序列化,
  其他欄位維持原樣;無法解析為 JSON 的內容(壞掉的 JSON 或重複的屬性名稱)改以原始字串做序數替換,檔案不會殘留。回傳
  `LineMcpOutboxRedactResult { CanceledCount, RedactedCount, RemovedFromMulticastCount, UnparsableCount }`,`RedactedCount`
  是任何欄位被改寫的項目數,`UnparsableCount` 是其中走原始字串替換的項目數。它是冪等的(再呼叫一次回全 0 且不寫檔)、只寫一次檔、
  預期內的失敗不擲例外、日誌只記筆數而不記 userId。**它不回收卡住的核准**(回收只在核准的入口做),所以查無此人永遠是全 0 且不寫檔。
  **保證**:回傳之前已經開始的核准、MCP 工具的提案寫入與直送都已完成並被抹除,回傳之後不會再以原收件人送出既有的紀錄;期間
  到達的核准、提案與直送排在它後面。**已刪除會員之後的新提案與新直送要由宿主自己阻擋。** 它**不是** MCP 工具。`userId` 空白、
  或不是 `U` 加 32 個小寫十六進位字元,是新的 `line.mcp.outbox_invalid_recipient`;store 不支援原子操作(或自訂服務沒有覆寫新的
  預設介面成員)時回新的 `line.mcp.outbox_redact_unsupported` —— 分類是 `Validation`,但意思是儲存體能力不支援,不是輸入有誤。

- **`Ozakboy.Line.Mcp` — `ILineMcpOutboxAtomicStore`, `LineMcpOutboxRedactResult`, `LineMcpOutboxRedaction`.** The optional
  `ILineMcpOutboxAtomicStore : ILineMcpOutboxStore` adds `UpdateManyAsync<TResult>(mutate, ct)`, which reads every item,
  lets `mutate` change them and writes at most once, all inside one lock (nothing is written when `Changed` is false or
  `mutate` throws). The built-in `InMemoryLineMcpOutboxStore` (now guarded by one lock instead of a
  `ConcurrentDictionary`) and `JsonFileLineMcpOutboxStore` implement it. An implementation may rerun `mutate`, so it must
  be free of side effects, must not return a `Task`, and the service never keeps an item reference beyond the delegate.
  `LineMcpOutboxRedaction` holds `RedactedValue = "redacted"` and the bilingual `CanceledReason =
  "收件人資料已刪除 / Recipient data erased"`; the new `LineMcpOutboxErrors.Interrupted = "送出中斷,結果不明 / Sending
  interrupted, outcome unknown"` is the error written when a stuck approval is reclaimed. The constructors of `LineSendTools`
  and `LineLiffTools` gain an optional trailing `ILineMcpOutboxService? service` parameter (the container fills it in) and the
  proposal writes and direct sends of those two and `LineRichMenuTools` run under the service's shared lock.
  **`Ozakboy.Line.Mcp` — `ILineMcpOutboxAtomicStore`、`LineMcpOutboxRedactResult`、`LineMcpOutboxRedaction`。** 選用的
  `ILineMcpOutboxAtomicStore : ILineMcpOutboxStore` 多一個 `UpdateManyAsync<TResult>(mutate, ct)`:在同一把鎖內讀出全部項目、
  交給 `mutate` 修改、最多寫一次(`Changed` 為 false 或 `mutate` 擲例外時不寫)。內建的 `InMemoryLineMcpOutboxStore`
  (改用一把鎖保護,不再用 `ConcurrentDictionary`)與 `JsonFileLineMcpOutboxStore` 都實作它。實作者可能重跑 `mutate`,所以它
  必須沒有副作用、不得回傳 `Task`,服務也不會在委派外保留項目的參考。`LineMcpOutboxRedaction` 放 `RedactedValue = "redacted"` 與
  中英雙語的 `CanceledReason = "收件人資料已刪除 / Recipient data erased"`;新的 `LineMcpOutboxErrors.Interrupted =
  "送出中斷,結果不明 / Sending interrupted, outcome unknown"` 是卡住的核准被回收時寫進的錯誤。`LineSendTools` 與 `LineLiffTools`
  的建構函式多一個選用的最後參數 `ILineMcpOutboxService? service`(容器會自動填入),這兩個與 `LineRichMenuTools` 的提案寫入與直送
  都在服務的共享鎖內進行。

- **`Ozakboy.Line` — two error codes.** `line.mcp.outbox_invalid_recipient` (`McpOutboxInvalidRecipient`) and
  `line.mcp.outbox_redact_unsupported` (`McpOutboxRedactUnsupported`).
  **`Ozakboy.Line` — 兩個錯誤代碼。** `line.mcp.outbox_invalid_recipient`(`McpOutboxInvalidRecipient`)與
  `line.mcp.outbox_redact_unsupported`(`McpOutboxRedactUnsupported`)。

### Fixed

- **`Ozakboy.Line.Mcp` — `ApproveAndSendAsync` could send twice and overwrite a concurrent decision.** It read the item,
  checked it was pending, sent it, and wrote the whole item back, with no lock: two concurrent approvals both sent, and
  the write-back could undo a concurrent cancel or edit. With a store that implements `ILineMcpOutboxAtomicStore` it now
  first moves the item from `PendingReview` to `Approved` in one atomic operation (the loser gets
  `line.mcp.outbox_invalid_status`), sends, and then conditionally moves `Approved` to `Sent` or `Failed`, **changing only
  `Status`, `SentAt` and `Error`**. `CancelAsync` and `RejectAsync` use the same conditional transition, so against an
  approval exactly one wins. An item left at `Approved` by a process that died mid-send, and not in flight in this process,
  is marked `Failed` with the error `LineMcpOutboxErrors.Interrupted` once its `DecidedAt` (or `CreatedAt` when there is
  none) is more than 10 minutes old, checked at the approval entry only — **never returned to review**, because that could
  send it twice. `SentAt` is read after the send finishes, and when the item is gone or no longer `Approved` at the end a
  warning is logged (the not-found error then says "sent but could not be recorded"). A store without the atomic
  interface logs one warning when the service is built.
  **`Ozakboy.Line.Mcp` — `ApproveAndSendAsync` 可能重複送出、也可能蓋掉並發的決定。** 原本是讀出、檢查待審、送出、整筆寫回,
  沒有任何鎖:兩次並發核准都會送出,寫回也可能抹掉並發的取消或編輯。store 實作 `ILineMcpOutboxAtomicStore` 時,現在先在一次
  原子操作裡把項目由 `PendingReview` 轉成 `Approved`(輸的一方得到 `line.mcp.outbox_invalid_status`)、送出,再條件更新
  `Approved` 為 `Sent` 或 `Failed`,**只改 `Status`、`SentAt` 與 `Error`**。`CancelAsync` 與 `RejectAsync` 用同一種條件轉移,
  與核准並發時恰有一邊勝出。行程在送出途中死掉而停在 `Approved`、且不在本行程進行中的項目,`DecidedAt`(沒有就用 `CreatedAt`)
  超過 10 分鐘後(只在核准的入口檢查)標為 `Failed`、`Error` 為 `LineMcpOutboxErrors.Interrupted` —— **絕不回到待審**,那會重送。
  `SentAt` 改在送出完成後才取;收尾時項目已不見或狀態不再是 `Approved`,會記一行警告(找不到的錯誤訊息註明「已送出但無法記錄」)。
  store 沒實作原子介面時,建構服務會記一次警告。

### Notes

- **Single instance only.** The service's read-write lock (approvals share it, an erasure takes it exclusively; lock order
  is always the service lock first, the store's lock second) protects one service instance. With several processes
  sharing one store, the host must keep approvals and erasures from overlapping.
  **只支援單一實例。** 服務的讀寫鎖(核准共享、抹除獨佔;鎖定順序固定為服務鎖在先、store 鎖在後)只保護一個服務實例。
  多個行程共用同一份儲存時,宿主要自己避免核准與抹除重疊。
- **A custom `ILineMcpOutboxStore` must implement `ILineMcpOutboxAtomicStore` to get the guarantees.** Without it, approve,
  reject and cancel keep the 0.6.0 behaviour (no concurrency guarantee) and `RedactRecipientAsync` answers
  `line.mcp.outbox_redact_unsupported`. Nothing breaks.
  **自訂的 `ILineMcpOutboxStore` 要實作 `ILineMcpOutboxAtomicStore` 才有這些保證。** 沒實作時,核准、退回、取消維持 0.6.0 的
  行為(沒有並發保證),`RedactRecipientAsync` 回 `line.mcp.outbox_redact_unsupported`。不會壞掉。
- The two new error codes, the literals `"redacted"`, `"收件人資料已刪除 / Recipient data erased"` and `"送出中斷,結果不明 /
  Sending interrupted, outcome unknown"` are contracts and will not change. A userId in a backup of the outbox file taken
  before the erasure is not erased.
  兩個新錯誤代碼、字面值 `"redacted"`、`"收件人資料已刪除 / Recipient data erased"` 與 `"送出中斷,結果不明 / Sending
  interrupted, outcome unknown"` 都是契約,不會改。抹除之前備份的待發佇列檔裡的 userId 不會被抹掉。

## [0.6.0] - 2026-12-11

LIFF and push-budget helpers for sites that sign members in through LIFF and send them a few pushes a month: a LIFF
sign-in endpoint for ASP.NET Core, a LIFF URL builder, a check for `liff.shareTargetPicker` messages, a structured
postback data type, and a push quota guard that keeps a site inside its monthly message quota. No existing error code,
category or method signature changed; every new member is additive.

給「用 LIFF 讓會員登入、每月只發幾則推播」這類網站的 LIFF 與推播額度工具:ASP.NET Core 的 LIFF 登入端點、LIFF 網址組裝、
`liff.shareTargetPicker` 訊息檢查、結構化的 postback 資料型別,以及讓網站不超出每月訊息額度的推播額度守門員。既有的錯誤代碼、
分類與方法簽章都沒有變;所有新成員都是新增的。

### Added

- **`Ozakboy.Line.AspNetCore` — LIFF sign-in endpoint.** `app.MapLineLiffLogin(pattern, options => …)` maps a POST-only
  endpoint. The front end sends `{ "idToken": "…", "accessToken": "…"(optional) }` as JSON. The endpoint checks the
  `Origin` header (the `Referer` origin when there is none) against an allow-list — by default only the request's own
  origin, normalised through `IdnHost` — and does so before it reads the body. It has LINE verify the id token, then checks
  `aud`, `exp`, `sub` and `iss` locally. With an access token it also checks `client_id`, reads the profile to confirm that
  the user ID equals `sub` (a different user is a 401), and then reads the friendship status. The host's `OnTokenValidated`
  receives a `LineLiffLoginContext` and returns `LineLiffLoginResult.Success(principal, properties?, returnUrl?)` or
  `Fail()`; the endpoint signs the principal in to `SignInScheme`. Success is `200 { userId, name, isFriend, returnUrl? }`;
  an error is `{ "error": "<code>" }` with 400 `invalid_request`, 401 `invalid_token` or `login_rejected`, 403
  `origin_not_allowed`, 503 `line_unavailable`. Every answer carries `Cache-Control: no-store`. `returnUrl` accepts only a
  same-site relative path. It needs the core `services.AddLineLogin(...)`.
  **`Ozakboy.Line.AspNetCore` — LIFF 登入端點。** `app.MapLineLiffLogin(pattern, options => …)` 掛上只收 POST 的端點。
  前端以 JSON 送 `{ "idToken": "…", "accessToken": "…"(選填) }`。端點在讀內容**之前**先比對 `Origin` 標頭(沒有時改看
  `Referer` 的 origin)與允許清單 —— 預設只允許請求自身的 origin,並以 `IdnHost` 正規化。接著請 LINE 驗證 id token,再
  在本地比對 `aud`、`exp`、`sub` 與 `iss`。有 access token 時還會驗 `client_id`、查個人檔案確認 userId 等於 `sub`(不同人回
  401),然後才查好友狀態。宿主的 `OnTokenValidated` 收到 `LineLiffLoginContext`,回傳
  `LineLiffLoginResult.Success(principal, properties?, returnUrl?)` 或 `Fail()`;端點把 principal 簽入 `SignInScheme`。
  成功是 `200 { userId, name, isFriend, returnUrl? }`;錯誤是 `{ "error": "<代碼>" }`,狀態碼 400 `invalid_request`、401
  `invalid_token` 或 `login_rejected`、403 `origin_not_allowed`、503 `line_unavailable`。所有回應都帶
  `Cache-Control: no-store`。`returnUrl` 只收本站相對路徑。需要核心的 `services.AddLineLogin(...)`。

- **`Ozakboy.Line` — `LineLiffUrl.Build`.** Builds `https://liff.line.me/{liffId}/{path}?{query}` for a message action.
  The LIFF ID must be digits, a hyphen, then alphanumerics, at most 64 characters. Every path segment and query component
  is encoded with `Uri.EscapeDataString`, so callers pass unencoded text. A fragment, an empty or dot segment, a query key
  that is empty or starts with `liff.`, and a result longer than the action URI limit all fail as the new
  `line.validation.invalid_liff_url`.
  **`Ozakboy.Line` — `LineLiffUrl.Build`。** 組出可放進訊息動作的 `https://liff.line.me/{liffId}/{path}?{query}`。LIFF ID
  必須是「數字-英數字」且不超過 64 字。路徑的每一段與查詢參數的每個片段都以 `Uri.EscapeDataString` 編碼,所以呼叫端傳入
  未編碼的原文。fragment、空段或 `.` 段、空的或以 `liff.` 開頭的查詢鍵,以及超過動作網址上限的結果,一律以新的
  `line.validation.invalid_liff_url` 失敗。

- **`Ozakboy.Line` — `LineShareTargetPicker.Validate` and `Serialize`.** Checks a message list before it goes to
  `liff.shareTargetPicker`: 1 to 5 messages; only text, image, video, audio, location, template and Flex; no quick reply;
  no `emojis` or `quoteToken` on a text message; and only URI actions inside a template or a Flex layout. Raw actions, Raw
  Flex nodes and verbatim-JSON Flex cannot be inspected, so they fail. `Serialize` returns the JSON array, escaped so it can
  sit in an HTML script block, for the front end to `JSON.parse` and hand to LIFF. A violation is the new
  `line.validation.share_target_picker`; a message's own failure is returned as it is.
  **`Ozakboy.Line` — `LineShareTargetPicker.Validate` 與 `Serialize`。** 在訊息交給 `liff.shareTargetPicker` 之前檢查:
  1 到 5 則;只收文字、圖片、影片、音訊、位置、範本與 Flex;不能帶快速回覆;文字訊息不能帶 `emojis` 或 `quoteToken`;
  範本與 Flex 裡只能有 URI 動作。Raw 動作、Raw Flex 節點與原樣 JSON 的 Flex 無法檢查,一律視為失敗。`Serialize`
  回傳 JSON 陣列(已跳脫,可直接嵌進 HTML 的 script 區塊),前端 `JSON.parse` 後交給 LIFF。違規是新的
  `line.validation.share_target_picker`;訊息自身的失敗原樣回傳。

- **`Ozakboy.Line` — `LinePostbackData`.** An immutable, insertion-ordered set of `key=value` pairs written as
  `key=value&key=value`, each side encoded with `Uri.EscapeDataString`. `Parse(data)` never throws, and `ParseAsync(data,
  store)` first fetches the text behind an `ozl:` token. `With(key, value)` returns a new instance; `ToDataString()`,
  `ToAction(label, displayText?)` and `ToActionAsync(store, label, …)` turn it back into a `PostbackAction` (the async form
  stages data over 300 characters in the store). A malformed string, a repeated or empty key, or a token handed to the
  synchronous `Parse` is the new `line.validation.invalid_postback_data`. Postback data has no signature, so it is never a
  basis for an authorisation decision.
  **`Ozakboy.Line` — `LinePostbackData`。** 不可變、保留插入順序的 `key=value` 集合,輸出成 `key=value&key=value`,
  鍵與值各自以 `Uri.EscapeDataString` 編碼。`Parse(data)` 永不擲例外,`ParseAsync(data, store)` 遇到 `ozl:` 代碼時先向儲存體
  取回原文。`With(key, value)` 回傳新實例;`ToDataString()`、`ToAction(label, displayText?)` 與
  `ToActionAsync(store, label, …)` 轉回 `PostbackAction`(非同步版會把超過 300 字的資料暫存進儲存體)。格式錯誤、鍵重複或為空、
  或把代碼交給同步的 `Parse`,都是新的 `line.validation.invalid_postback_data`。postback 資料沒有簽章,不得作為權限判斷的依據。

- **`Ozakboy.Line` — push quota guard.** `services.AddLinePushQuotaGuard(options => …)` registers
  `ILinePushQuotaGuard`, which reserves quota before a send and commits the outcome after it. Each request names a category
  and an importance tier from 1 (most important) to 3. Tiers 2 and 3 must leave a share of the monthly quota after the send:
  `Tier2MinRemainingRatio` 0.3 and `Tier3MinRemainingRatio` 0.6 by default, judged on the ratio **after** sending, so one
  large tier 3 bulk send is refused instead of eating into the reserve. An optional `ILinePushRecipientPolicy` gives each
  recipient a monthly cap (tier 1 is exempt). Reserving is indivisible with reading the remainder, a reservation that is not
  committed is released after `ReservationTimeout` (ten minutes) when the ledger is next used, and the month turns over at
  Japan time. LINE's figures are cached for ten minutes; after a failure the guard backs off, and may reuse the last good
  snapshot for up to an hour. A `MonthlyBudget` replaces LINE's figures when LINE answers `none` or the lookup fails, and an
  unknown quota lets only tier 1 through. A refusal is a successful `Result` carrying `LinePushQuotaDecision.DenialReason`
  (`recipient_cap`, `tier_reserve`, `quota_exhausted`, `quota_unknown`). The ledger is an `ILinePushLedgerStore` — in
  memory by default, `UseJsonFile(path)` for a file, or the host's own (an EF Core implementation is the intended route);
  `AutoPurgeKeepMonths` can purge old months and is off by default. `PushWithQuotaAsync` and `MulticastWithQuotaAsync` wrap
  reserve, send and commit and count an unknown outcome as sent; `GetStatusAsync` and `GetRecipientSentCountAsync` report
  usage; `LinePushQuotaMonths.GetMonthKey` gives the `yyyy-MM` key (Japan time) for hosts that query the ledger themselves.
  **`Ozakboy.Line` — 推播額度守門員。** `services.AddLinePushQuotaGuard(options => …)` 註冊 `ILinePushQuotaGuard`:送出前先預留
  額度,送出後提交結果。每次請求帶一個類別與 1(最重要)到 3 的重要性分級。分級 2、3 送出後必須留下一定比例的月額度:
  預設 `Tier2MinRemainingRatio` 0.3、`Tier3MinRemainingRatio` 0.6,看的是**送出之後**的比例,所以一次大量的分級 3 群發會被擋下,
  而不是先放行再吃掉保留的額度。選配的 `ILinePushRecipientPolicy` 給每位收件人一個每月上限(分級 1 豁免)。「算剩餘」與「寫預留」
  不可分割;沒提交的預留在帳本下次被用到時,於 `ReservationTimeout`(10 分鐘)後釋放;換月以日本時間為準。LINE 的額度數字快取
  10 分鐘,查詢失敗後會退避,並可沿用上一次成功的快照最多 1 小時。LINE 回 `none`(不限量)或查詢失敗時,`MonthlyBudget` 取代 LINE
  的數字;額度不明時只放行分級 1。拒絕是**成功的** `Result`,原因在 `LinePushQuotaDecision.DenialReason`(`recipient_cap`、
  `tier_reserve`、`quota_exhausted`、`quota_unknown`)。帳本是 `ILinePushLedgerStore` —— 預設用記憶體,`UseJsonFile(path)` 用檔案,
  或由宿主自己實作(預期用 EF Core);`AutoPurgeKeepMonths` 可清除舊月份,預設關閉。`PushWithQuotaAsync` 與
  `MulticastWithQuotaAsync` 包好預留、送出、提交,並把結果不明記成已送;`GetStatusAsync` 與 `GetRecipientSentCountAsync` 回報用量;
  `LinePushQuotaMonths.GetMonthKey` 給自己查帳本的宿主取得 `yyyy-MM`(日本時間)月份鍵。

- **New error codes.** `line.validation.invalid_liff_url`, `line.validation.share_target_picker`,
  `line.validation.invalid_postback_data`, `line.validation.invalid_push_quota_request` (a tier outside 1 to 3, an empty
  category, empty or repeated recipients, a cost that is not positive, or bad commit arguments), `line.quota.ledger_unavailable`
  (a damaged or unreadable ledger — the guard lets nothing through and never reads it as empty) and
  `line.quota.reservation_not_found` (a commit whose reservation is not in the ledger).
  **新增錯誤代碼。** `line.validation.invalid_liff_url`、`line.validation.share_target_picker`、
  `line.validation.invalid_postback_data`、`line.validation.invalid_push_quota_request`(分級不在 1~3、類別為空、收件人為空或
  重複、成本不是正數,或提交參數不合法)、`line.quota.ledger_unavailable`(帳本損毀或讀不到 —— 守門員一律不放行,絕不當成空帳本)
  與 `line.quota.reservation_not_found`(提交時在帳本裡找不到那筆預留)。

### Changed

- **`Ozakboy.Line.AspNetCore`** turns off analyzer rules CA1054, CA1055 and CA1056, for the same reason as the core package:
  addresses stay strings, so the `returnUrl` the host supplies reaches the front end exactly as given. This changes no
  behaviour.
  **`Ozakboy.Line.AspNetCore`** 關閉分析器規則 CA1054、CA1055 與 CA1056,理由與核心套件相同:位址一律維持 string,
  宿主給的 `returnUrl` 才能原樣回到前端。行為沒有任何改變。

- **`Ozakboy.Line.Mcp`** moves to 0.6.0 for version alignment only. Tool names, behaviour, the review queue and the key gate
  are unchanged.
  **`Ozakboy.Line.Mcp`** 只為對齊版號升到 0.6.0。工具名稱與行為、待審佇列與金鑰閘都沒有變。

### Notes

- The quota guard's lock protects concurrency **inside one process**. Running several instances against one ledger needs
  protection of the host's own. The default and JSON-file ledgers are single-process too.
  額度守門員的鎖只保護**同一個行程內**的並行。多個執行個體共用一個帳本時,需要宿主自己的保護;預設的記憶體帳本與 JSON 檔帳本
  同樣只適用單一行程。
- The JSON-file ledger rewrites the whole file on every write and reads it several times per decision, so it suits small
  volumes — a few thousand records a month. Set `AutoPurgeKeepMonths` to keep it from growing; for larger volumes implement
  `ILinePushLedgerStore`.
  JSON 檔帳本每次寫入都重寫整個檔案、每次判決會讀好幾次,只適合小量(每月數千筆以內)。設定 `AutoPurgeKeepMonths` 避免檔案
  無限成長;量大請自行實作 `ILinePushLedgerStore`。
- The LIFF sign-in endpoint does **no rate limiting** and ships no front-end script. Add `RequireRateLimiting(...)` on the
  builder `MapLineLiffLogin` returns. The Origin check is CSRF protection, not access control: a non-browser client can set
  any header, so the id token verification is the real gate. Behind a reverse proxy, configure `ForwardedHeaders` or list the
  public origin in `AllowedOrigins`.
  LIFF 登入端點**不做限流**,也不附前端腳本。請在 `MapLineLiffLogin` 回傳的建構器上加 `RequireRateLimiting(...)`。Origin 檢查
  是 CSRF 防護,不是存取控制:非瀏覽器的用戶端可以任意設定標頭,真正的把關是 id token 驗證。在反向代理後面時,請設定
  `ForwardedHeaders`,或把對外的 origin 填進 `AllowedOrigins`。
- `isFriend` from the LIFF endpoint is bound to the id token's identity: the endpoint reads it only after confirming that
  the access token belongs to the same user as the id token. Do not link accounts in `OnTokenValidated` — the endpoint
  requires no existing sign-in and a successful call overwrites the identity already signed in to that scheme.
  LIFF 端點的 `isFriend` 已與 id token 的身分綁定:端點確認 access token 與 id token 是同一位使用者之後才查詢。不要在
  `OnTokenValidated` 做帳號連結 —— 端點不要求既有登入,成功時還會覆蓋該方案目前已登入的身分。
- The six new error code strings, the LIFF endpoint's status codes and `error` values, and the quota guard's denial reasons,
  source strings and ledger status strings are a public contract and do not change once published.
  六個新錯誤代碼的字串、LIFF 端點的狀態碼與 `error` 值,以及額度守門員的拒絕原因、來源字串與帳本狀態字串,都是公開契約,
  發佈後不再更動。

## [0.5.0] - 2026-10-27

A typed model for Flex messages: build a layout in C#, read the JSON from LINE's Flex Message Simulator back into the
same model, and have it checked before anything is sent. Nodes the model does not know are never lost. No existing
error code, category or method signature changed; every new member is additive, and the verbatim-JSON path
(`FlexMessage.FromJson`) works exactly as before.

Flex Message 的強型別模型:用 C# 組版面、把 LINE Flex Message Simulator 的 JSON 讀回同一套模型,並在送出之前檢查。
模型不認得的節點絕不會遺失。既有的錯誤代碼、分類與方法簽章都沒有變;所有新成員都是新增的,原樣 JSON 的路徑
(`FlexMessage.FromJson`)與先前完全相同。

### Added

- **`Ozakboy.Line` — the Flex model.** The `Ozakboy.Line.Messaging.Messages.Flex` namespace: containers
  `FlexBubble` and `FlexCarousel`; components `FlexBox`, `FlexText` (with `FlexSpan`), `FlexImage`, `FlexVideo`,
  `FlexIcon`, `FlexButton`, `FlexSeparator` and `FlexFiller`; `FlexLinearGradient`, `FlexBubbleStyles` and
  `FlexBlockStyle`; and the escape hatches `RawFlexContainer` / `RawFlexComponent`. Every valued field (size,
  spacing, colour, aspect ratio, border width, corner radius …) is a plain `string`, with the keywords and value
  factories in static classes — `FlexSize.Xl`, `FlexSize.Px(20)`, `FlexSpacing.Md`, `FlexColor.Rgb(0x11, 0x22, 0x33)`,
  `FlexAspectRatio.Of(20, 13)` and so on. `new FlexMessage(altText, container)` and `FlexMessage.Container` join the
  existing `JsonElement` constructor and `Contents`.
  **`Ozakboy.Line` — Flex 模型。** `Ozakboy.Line.Messaging.Messages.Flex` 命名空間:容器 `FlexBubble` 與
  `FlexCarousel`;元件 `FlexBox`、`FlexText`(含 `FlexSpan`)、`FlexImage`、`FlexVideo`、`FlexIcon`、`FlexButton`、
  `FlexSeparator` 與 `FlexFiller`;`FlexLinearGradient`、`FlexBubbleStyles` 與 `FlexBlockStyle`;以及逃生口
  `RawFlexContainer` / `RawFlexComponent`。所有帶值的欄位(尺寸、間距、顏色、長寬比、框線寬度、圓角 …)一律是
  `string`,關鍵字與量值工廠放在靜態類別 —— `FlexSize.Xl`、`FlexSize.Px(20)`、`FlexSpacing.Md`、
  `FlexColor.Rgb(0x11, 0x22, 0x33)`、`FlexAspectRatio.Of(20, 13)` 等。`new FlexMessage(altText, container)` 與
  `FlexMessage.Container` 加進既有的 `JsonElement` 建構子與 `Contents` 旁邊。

- **`Ozakboy.Line` — `FlexMessage.Parse`.** Reads layout JSON — typically pasted from the Flex Message Simulator —
  into the typed model. A node that carries a field the model does not know, has the wrong kind of value, or has an
  unknown `type` is kept **as a whole** in a `RawFlexComponent` / `RawFlexContainer` and written back exactly as it
  came, so reading and writing back loses nothing and a LINE field added next year does not vanish from an old
  package. `FlexContainer.GetRawNodePaths()` lists those nodes, in the same path format validation uses. Actions in
  the layout are read as `RawAction`.
  **`Ozakboy.Line` — `FlexMessage.Parse`。** 把版面 JSON(通常是從 Flex Message Simulator 貼來的)讀成強型別模型。
  節點含有模型不認得的欄位、值的型別不符或 `type` 未知時,**整個節點**以 `RawFlexComponent` /
  `RawFlexContainer` 保存並原樣寫回,所以讀回再寫出不掉資料,明年 LINE 新增的欄位也不會在舊版套件裡消失。
  `FlexContainer.GetRawNodePaths()` 以驗證用的路徑格式列出這些節點。版面裡的動作讀回時是 `RawAction`。

- **`Ozakboy.Line` — Flex validation.** `FlexMessage.Validate()` now checks a typed layout and the client calls it
  before every send: a carousel holds 1 to 12 bubbles; a bubble has at least one of header, hero, body and footer;
  the hero is an image, a box or a video; a video appears only as a hero, with an image or box `altContent` and a
  URI action; a baseline box holds only text, icon and filler; `layout` is present and known; `text` and `contents`
  are exclusive; `flex` and `maxLines` are not negative; keyword fields (size, align, gravity, weight, style,
  decoration, position, aspect mode, button height and style, justify, align items …) take their allowed values;
  margins, spacings, paddings, offsets, widths, heights, corner radii and border widths take a keyword, `{n}px` or
  (where it applies) `{n}%`; colours are `#RRGGBB` or `#RRGGBBAA`; aspect ratios are `w:h`; gradient angles are
  `{n}deg`; image, icon and video URLs are https and at most 2000 characters; every action goes through the existing
  action check with the 20-character label limit; and the layout JSON stays within its size limit. A failure is the
  new `line.validation.invalid_flex` (`LineErrorCodes.InvalidFlex`), its message carries the layout path such as
  `contents[2].body.contents[0].url`, and **no request is sent**. The limits are in `LineMessagingLimits`
  (`MaxFlexCarouselBubbles`, `MinFlexCarouselBubbles`, `MaxFlexBubbleBytes`, `MaxFlexCarouselBytes`).
  **`Ozakboy.Line` — Flex 驗證。** `FlexMessage.Validate()` 現在會檢查強型別版面,用戶端每次送出前都會呼叫:
  輪播 1~12 個氣泡;氣泡至少有 header、hero、body、footer 其中之一;hero 是 image、box 或 video;video 只能當
  hero,且 `altContent` 是 image 或 box、動作是 URI 動作;baseline 方塊只能放 text、icon、filler;`layout` 必填且
  合法;`text` 與 `contents` 二選一;`flex`、`maxLines` 不得為負;關鍵字欄位(size、align、gravity、weight、style、
  decoration、position、aspectMode、按鈕 height / style、justifyContent、alignItems …)只收允許的值;margin、
  spacing、padding、offset、width、height、cornerRadius、borderWidth 收關鍵字、`{n}px`,或(適用時)`{n}%`;
  顏色是 `#RRGGBB` 或 `#RRGGBBAA`;長寬比是 `w:h`;漸層角度是 `{n}deg`;image、icon、video 的位址是 https 且不超過
  2000 字;每個動作走既有的動作檢查,label 上限 20;版面 JSON 不超過大小上限。失敗是新的
  `line.validation.invalid_flex`(`LineErrorCodes.InvalidFlex`),訊息帶版面路徑(例如
  `contents[2].body.contents[0].url`),而且**一個請求都不送**。上限放在 `LineMessagingLimits`
  (`MaxFlexCarouselBubbles`、`MinFlexCarouselBubbles`、`MaxFlexBubbleBytes`、`MaxFlexCarouselBytes`)。

- **`Ozakboy.Line.Mcp` — `line_validate_flex`.** A read-only tool that takes a Flex layout JSON (a bubble, a
  carousel, or a whole `type=flex` message) and an optional `altText`, and answers whether it parses into the typed
  model, which nodes were kept as Raw (and so are not validated), the local validation result, and the JSON size
  against its limit — so an outside AI can check a layout before queueing it. It sends nothing, skips the review
  queue and counts against no daily cap.
  **`Ozakboy.Line.Mcp` — `line_validate_flex`。** 唯讀工具,收 Flex 版面 JSON(bubble、carousel,或整則
  `type=flex` 訊息)與選填的 `altText`,回答能否解析為強型別、哪些節點被保留為 Raw(因此不被驗證)、本地驗證
  結果,以及 JSON 大小與其上限 —— 讓外部 AI 在排進佇列之前先自檢。它不送出任何東西、不進待審佇列、不計每日額度。

- **New error code.** `line.validation.invalid_flex`. Existing codes are untouched.
  **新錯誤代碼。** `line.validation.invalid_flex`。既有代碼不動。

### Changed

- `FlexMessage.Validate()` on the verbatim-JSON path (`FromJson` / the `JsonElement` constructor) now also applies the
  JSON size limit. Everything else about that path — no structural check, sent as given — is unchanged.
  原樣 JSON 路徑(`FromJson` / `JsonElement` 建構子)的 `FlexMessage.Validate()` 現在也套用 JSON 大小上限;
  該路徑的其他行為(不檢查結構、原樣送出)不變。

### Notes

- **Raw is the way out, and it is not validated.** `RawFlexContainer`, `RawFlexComponent`, `RawAction` and the
  verbatim-JSON path are not checked beyond the overall size. Reading JSON back never fails on something unknown:
  the whole node is kept as Raw instead, which is also why a layout read from the Simulator validates only as far as
  the model reaches — `GetRawNodePaths()` and `line_validate_flex` say where that stops. The deprecated `spacer` is
  deliberately not modelled and reads back as `RawFlexComponent`.
  **Raw 是出路,而且不驗。** `RawFlexContainer`、`RawFlexComponent`、`RawAction` 與原樣 JSON 路徑除了整體大小外都不
  檢查。讀回 JSON 絕不因為遇到不認得的東西而失敗:整個節點改以 Raw 保存,這也表示從 Simulator 讀回的版面只驗到
  模型涵蓋的範圍 —— `GetRawNodePaths()` 與 `line_validate_flex` 會告訴你在哪裡中斷。已廢止的 `spacer` 刻意不建模,
  讀回時是 `RawFlexComponent`。

- **Values are strings, not enums.** `3xl`, `20px`, `50%`, `1.91:1`, `#RRGGBBAA` and `90deg` do not fit an
  enumeration, and an enum would turn every value LINE adds later into a package release. The static classes give
  the keywords names; validation catches a misspelling before LINE does.
  **值是字串,不是列舉。** `3xl`、`20px`、`50%`、`1.91:1`、`#RRGGBBAA` 與 `90deg` 裝不進列舉,而且列舉會讓 LINE
  日後新增的每個值都得等套件發版。靜態類別替關鍵字取了名字;拼錯會在 LINE 之前被驗證擋下。

- **Limits that are the specification's best reading.** The size limit is 30 KB for a bubble and 50 KB for a
  carousel, counted in unescaped UTF-8 bytes (the smaller of the two possible counts, to err towards letting a
  message through); padding and offsets also accept `{n}%`; whether a bubble holding a video may sit in a carousel is
  not checked. A rule that proves too strict is a bug — the way out is a Raw node, and the fix is to relax the rule.
  **以規格最佳解讀訂的上限。** 大小上限氣泡 30 KB、輪播 50 KB,以未跳脫的 UTF-8 位元組計(兩種算法中較小者,
  寧可放行);padding 與 offset 也接受 `{n}%`;含 video 的氣泡能否放進輪播不檢查。規則太嚴就是 bug —— 出路是 Raw
  節點,修正方式是放寬規則。

## [0.4.0] - 2026-10-27

Several official accounts on one site, an event-handler base class for webhooks with maintenance mode and error
notification, long postback data staged behind a short token, and a single-image imagemap. Webhook endpoints, auto
reply and the MCP tools now work per channel. No existing error code, category or method signature changed; every
new member is additive, and a host that registers one unnamed channel behaves exactly as before.

同一個站台掛多個官方帳號、webhook 的事件處理常式基底類別(附維護模式與錯誤通知)、超長的 postback 資料暫存在短代碼
後面,以及單圖 imagemap。webhook 端點、自動回覆與 MCP 工具現在都能依 channel 運作。既有的錯誤代碼、分類與方法簽章
都沒有變;所有新成員都是新增的,只註冊一個未具名 channel 的宿主行為與先前完全相同。

### Added

- **`Ozakboy.Line` — multiple channels.** `AddLineMessaging(name, …)` and `AddLineLiff(name, …)` (each with an
  options-delegate and an `IConfiguration` form) register a named channel; `ILineMessagingClientFactory` and
  `ILineLiffClientFactory` give `Get(name)`, `Contains(name)` and `ChannelNames`. The empty string is the default
  channel. A **named** registration is keyed only; the **unnamed** one is the keyed `""` entry and the plain
  `ILineMessagingClient` / `ILineLiffClient`, the same instance. Registering a name again **replaces** the earlier
  registration as a whole — configure delegate, keyed service and listing — so a stale secret cannot survive.
  `ILineMessagingClient.ChannelName` (a default interface member, so existing implementations keep compiling) says
  which channel a client is bound to, and `LineHttpClientNames.ForMessaging(name)` / `ForLiff(name)` name each
  channel's `HttpClient`. `line.not_configured` holds per channel.
  **`Ozakboy.Line` — 多 channel。** `AddLineMessaging(name, …)` 與 `AddLineLiff(name, …)`(各有委派與
  `IConfiguration` 兩種形式)註冊具名 channel;`ILineMessagingClientFactory` 與 `ILineLiffClientFactory` 提供
  `Get(name)`、`Contains(name)` 與 `ChannelNames`。空字串是預設 channel。**具名**註冊只註冊 keyed 服務;**未具名**
  的是 keyed `""` 加上一般的 `ILineMessagingClient` / `ILineLiffClient`,同一個實例。同名再註冊會把先前的註冊
  **整個取代**(設定委派、keyed 服務與登記項目),舊密鑰不會殘留。`ILineMessagingClient.ChannelName`(預設介面
  成員,既有實作照常編譯)說明用戶端綁在哪個 channel,`LineHttpClientNames.ForMessaging(name)` /
  `ForLiff(name)` 是各 channel 的 `HttpClient` 名稱。`line.not_configured` 逐 channel 成立。

- **`Ozakboy.Line` — webhook event handlers.** `LineWebhookHandler` is an abstract base with 21 `On*Async` methods
  that do nothing by default: a message event reaches `OnMessageAsync` first and then `OnTextMessageAsync`,
  `OnImageMessageAsync` and the like, and a type this version does not know reaches `OnUnknownEventAsync`. Each
  event gets a `LineWebhookContext` carrying the event, the `ChannelName`, that channel's `Messaging` client, the
  `AutoReplyOutcome` and an `Items` bag; `ReplyAsync` and `ReplyTextAsync` reply with the event's token **once** —
  any reply that passes the local checks and goes out counts as using it even if LINE refuses, a second one answers
  `line.webhook.reply_token_used` locally without sending, and an event without a token answers
  `line.webhook.no_reply_token`; neither throws. The base class does not swallow exceptions, isolation being the
  endpoint's job.
  **`Ozakboy.Line` — webhook 事件處理常式。** `LineWebhookHandler` 是抽象基底,有 21 個預設不做事的 `On*Async`:
  message 事件先進 `OnMessageAsync`,再進 `OnTextMessageAsync`、`OnImageMessageAsync` 等細分的方法,這個版本不認得
  的型別走 `OnUnknownEventAsync`。每個事件有一個 `LineWebhookContext`,帶事件、`ChannelName`、該 channel 的
  `Messaging` 用戶端、`AutoReplyOutcome` 與 `Items` 字典;`ReplyAsync` 與 `ReplyTextAsync` 用事件的權杖回覆,
  而且**只能一次** —— 任何通過本地檢查而送出的回覆都算用掉,即使 LINE 拒絕;第二次在本地回
  `line.webhook.reply_token_used` 且不送,沒有權杖的事件回 `line.webhook.no_reply_token`,兩者都不擲例外。
  基底類別不吞例外,隔離是端點的責任。

- **`Ozakboy.Line.AspNetCore` — handler endpoint, maintenance mode and error notification.**
  `AddLineWebhookHandler<THandler>()` registers a handler as scoped and `MapLineWebhook<THandler>(pattern, options?)`
  dispatches to it, with the status-code contract unchanged. `LineWebhookEndpointOptions.Maintenance` answers a
  non-administrator's event with a maintenance text instead of reaching the handler or auto reply; it judges by
  `Source.UserId` (a group event too, and one with no `UserId` counts as a non-administrator), and an event with no
  reply token or `mode` of `standby` is dropped without a reply. `LineWebhookEndpointOptions.ErrorNotification`
  pushes a description to each administrator when a handler throws: each push fails on its own, the whole is capped
  at ten seconds and 5000 characters, and the status stays 200. Both are copied when the endpoint is mapped, and
  mapping throws for an enabled feature with an empty allow-list or blank reply text, or with the handler or client
  not registered. `LineWebhookItems.MaintenanceSkipped` marks a request that held something back.
  **`Ozakboy.Line.AspNetCore` — 處理常式端點、維護模式與錯誤通知。** `AddLineWebhookHandler<THandler>()` 以 scoped
  註冊處理常式,`MapLineWebhook<THandler>(pattern, options?)` 把事件分派給它,狀態碼契約不變。
  `LineWebhookEndpointOptions.Maintenance` 讓非管理員的事件改收到維護中的文字,不進處理常式也不跑自動回覆;
  它看 `Source.UserId`(群組事件也一樣,沒有 `UserId` 視為非管理員),沒有回覆權杖或 `mode` 為 `standby` 的事件
  直接丟掉不回。`LineWebhookEndpointOptions.ErrorNotification` 在處理常式擲出例外時推播說明給每一位管理員:
  每次推播各自失敗,整體上限十秒、整則 5000 字,狀態仍是 200。兩者都在掛端點當下複製,開啟卻白名單為空、
  回覆文字空白、或處理常式 / 用戶端沒註冊時,掛端點當下就擲例外。`LineWebhookItems.MaintenanceSkipped` 標記
  本次請求有事件被擋下。

- **`Ozakboy.Line.AspNetCore` — webhook per channel.** `LineWebhookEndpointOptions.ChannelName` pins an endpoint to
  one channel and `ChannelRouteParameter` takes the name from a route value (`/line/webhook/{channel}`); they are
  mutually exclusive, and setting both throws while mapping. The signature is checked against
  `IOptionsMonitor<LineMessagingOptions>.Get(name).ChannelSecret`, and **a name outside
  `ILineMessagingClientFactory.ChannelNames` is a 401 before anything is touched** — no body read, no options
  fetched, never a signature checked against an empty secret. Once it verifies the name is in
  `HttpContext.Items[LineWebhookItems.ChannelName]`, and the context's `ChannelName` and `Messaging` follow it;
  auto reply, the maintenance reply and error notification use that channel too. With neither option set nothing
  changes. The whole-payload overload gained a form taking `LineWebhookEndpointOptions` (after the handler, so no
  existing call becomes ambiguous), of which only the two channel options apply.
  **`Ozakboy.Line.AspNetCore` — 依 channel 的 webhook。** `LineWebhookEndpointOptions.ChannelName` 把端點固定在
  一個 channel,`ChannelRouteParameter` 從路由值取名稱(`/line/webhook/{channel}`);兩者互斥,都設會在掛端點
  當下擲例外。驗簽用 `IOptionsMonitor<LineMessagingOptions>.Get(name).ChannelSecret`,**名稱不在
  `ILineMessagingClientFactory.ChannelNames` 內,在碰任何東西之前就回 401** —— 不讀內容、不取選項、絕不拿空密鑰
  去驗簽。驗過之後名稱放在 `HttpContext.Items[LineWebhookItems.ChannelName]`,脈絡的 `ChannelName` 與
  `Messaging` 跟著走;自動回覆、維護中的回覆與錯誤通知也用該 channel。兩個選項都不設時完全沒變。整批內容的多載
  多了一個接 `LineWebhookEndpointOptions` 的形式(放在處理常式之後,既有呼叫不會因此歧義),其中只有兩個 channel
  選項生效。

- **`Ozakboy.Line` — postback data staging.** `ILinePostbackDataStore` (`StoreAsync`, `GetAsync`,
  `PurgeExpiredAsync`; in memory or a JSON file, with a lifetime) keeps data too long for a postback action behind a
  token `ozl:` plus 32 lowercase hex characters. `AddLinePostbackData`, `LinePostbackDataOptions`,
  `PostbackAction.CreateStoredAsync` (which stages short data too), `LinePostbackDataResolver.ResolveAsync` and
  `LineWebhookContext.ResolvePostbackDataAsync` close the loop; the last answers `line.webhook.not_postback` for an
  event that is not a postback and `line.not_configured` for a token with no store. A token the store cannot find
  and an expired one are the same failure, `line.postback.expired`; data over the store's cap fails as
  `line.validation.postback_data_too_long`.
  **`Ozakboy.Line` — postback 資料暫存。** `ILinePostbackDataStore`(`StoreAsync`、`GetAsync`、
  `PurgeExpiredAsync`;記憶體或 JSON 檔,有有效期限)把 postback 動作裝不下的長資料放在代碼後面,代碼是 `ozl:`
  加 32 個小寫十六進位字元。`AddLinePostbackData`、`LinePostbackDataOptions`、`PostbackAction.CreateStoredAsync`
  (短資料也照存)、`LinePostbackDataResolver.ResolveAsync` 與 `LineWebhookContext.ResolvePostbackDataAsync`
  把流程接起來;最後一個對非 postback 事件回 `line.webhook.not_postback`,對沒有儲存體的代碼回
  `line.not_configured`。儲存體找不到的代碼與已過期的是同一個失敗 `line.postback.expired`;資料超過儲存體上限
  是 `line.validation.postback_data_too_long`。

- **`Ozakboy.Line` — single-image imagemap (experimental).** `ImagemapMessage.ForSingleImage(imageUrl, altText,
  height, action)` takes one image and makes all of it the tap area, so the 240 / 300 / 460 / 700 / 1040 variants are
  not needed. It appends `?` (or `&`) to the address, adds nothing when it already ends in either, and refuses a
  `#`. This relies on LINE appending `/{width}` and the server ignoring the resulting query string, which LINE does
  not guarantee.
  **`Ozakboy.Line` — 單圖 imagemap(實驗性)。** `ImagemapMessage.ForSingleImage(imageUrl, altText, height,
  action)` 只用一張圖、整張都是點擊範圍,不必準備 240 / 300 / 460 / 700 / 1040 多種尺寸。它在位址後補 `?`(或
  `&`),尾端本來就是這兩者就不補,含 `#` 的位址直接拒絕。這依賴 LINE 會接上 `/{width}`、伺服器會忽略多出來的
  query,而 LINE 沒有保證過這件事。

- **`Ozakboy.Line` — auto reply per channel.** `LineAutoReplyRule.ChannelName` pins a rule to a channel; null or
  empty means every channel, which is also how a rule stored before 0.4.0 reads back. Only the rules for the current
  channel are considered, with the selection order unchanged (`LineAutoReplyMatcher.ForChannel` does the filtering).
  `ILineAutoReplyService.HandleAsync(evt, channelName)` is a new overload — a default interface member, so
  existing implementations compile, and one that knows only the default channel fails other names with
  `line.not_configured` — and the existing overload means the default channel. `LineAutoReplyService` takes an
  `ILineMessagingClientFactory`, replies through the channel's own client, and looks `{{displayName}}` up with it;
  the old constructor taking an `ILineMessagingClient` stays and serves the default channel only.
  **`Ozakboy.Line` — 依 channel 的自動回覆。** `LineAutoReplyRule.ChannelName` 把規則綁在一個 channel;null 或空字串
  代表所有 channel,0.4.0 之前存下的規則讀回來也是如此。比對時只考慮適用於目前 channel 的規則,挑選順序不變
  (篩選由 `LineAutoReplyMatcher.ForChannel` 做)。`ILineAutoReplyService.HandleAsync(evt, channelName)` 是新的
  多載 —— 預設介面成員,既有實作照常編譯;只認得預設 channel 的實作對其他名稱回 `line.not_configured` —— 既有
  的多載代表預設 channel。`LineAutoReplyService` 改注入 `ILineMessagingClientFactory`,用該 channel 自己的用戶端
  回覆、查 `{{displayName}}`;舊的注入 `ILineMessagingClient` 的建構子保留,只服務預設 channel。

- **`Ozakboy.Line.Mcp` — a channel per endpoint.** `LineMcpOptions.ChannelName` (empty, the default channel, unless
  set) picks the channel whose Messaging and LIFF clients every tool and `ILineMcpOutboxService` use, through the new
  `LineMcpClients`; the default channel prefers a directly registered client, so a host with no factory carries on
  working. A channel that is not registered makes every tool answer `line.not_configured` instead of throwing, sends
  nothing and never falls back to another account; the sending tools and `line_replace_rich_menu` refuse at proposal
  time. `line_get_bot_info` reports `channelName`, and `line_upsert_auto_reply` and `line_test_auto_reply` take an
  optional `channelName`. No tool was renamed or removed.
  **`Ozakboy.Line.Mcp` — 每個端點一個 channel。** `LineMcpOptions.ChannelName`(沒設就是空字串,即預設 channel)
  經新的 `LineMcpClients` 決定所有工具與 `ILineMcpOutboxService` 用哪個 channel 的 Messaging 與 LIFF 用戶端;
  預設 channel 優先用直接註冊的用戶端,沒有工廠的舊宿主照常可用。channel 沒有註冊時,所有工具回
  `line.not_configured` 而不是擲例外,什麼都不送、也不退回別的帳號;送出類工具與 `line_replace_rich_menu` 在提出
  時就拒絕。`line_get_bot_info` 多回 `channelName`,`line_upsert_auto_reply` 與 `line_test_auto_reply` 多了選填的
  `channelName`。沒有任何工具改名或移除。

- **New error codes.** `line.webhook.no_reply_token`, `line.webhook.reply_token_used`, `line.webhook.not_postback`,
  `line.postback.expired` and `line.validation.postback_data_too_long`. Existing codes are untouched.
  **新錯誤代碼。** `line.webhook.no_reply_token`、`line.webhook.reply_token_used`、`line.webhook.not_postback`、
  `line.postback.expired` 與 `line.validation.postback_data_too_long`。既有代碼不動。

### Changed

- The test projects now build with no warnings at all. Nothing in the packages changed for it.
  測試專案現在完全沒有警告。套件本身沒有為此改動。

### Notes

- **Contract behaviour added in this release.** The empty string is the default channel; an unnamed registration is
  keyed `""` and unkeyed, the same instance, while a named one is keyed only. An unknown webhook channel is always a
  401, decided before the body or the options are touched, and `LineWebhookItems.ChannelName` is a contract like the
  other key names. A reply token is single-use: a reply that passes the local checks counts as spent even if LINE
  rejects it. Maintenance mode judges by `Source.UserId`. A staged postback token is `ozl:` plus 32 lowercase hex
  characters, and a missing token and an expired one are the same failure; staged data is as unsigned as plain
  `Data`, so it cannot carry an authorisation decision alone. `ForSingleImage` is experimental. An auto reply rule
  with an empty `ChannelName` applies to every channel.
  **本版新增的契約行為。** 空字串是預設 channel;未具名的註冊是 keyed `""` 加 unkeyed、同一個實例,具名的只有
  keyed。webhook 的未知 channel 一律 401,而且在碰內容與選項之前就決定;`LineWebhookItems.ChannelName` 與其他
  鍵名一樣是契約。回覆權杖只能用一次:通過本地檢查而送出的回覆就算用掉,即使 LINE 拒絕。維護模式看
  `Source.UserId`。暫存的 postback 代碼是 `ozl:` 加 32 個小寫十六進位字元,找不到與過期是同一個失敗;暫存的
  資料和一般的 `Data` 一樣沒有簽章,不能單靠它做權限判斷。`ForSingleImage` 是實驗性的。自動回覆規則的
  `ChannelName` 為空代表適用所有 channel。

## [0.3.0] - 2026-10-27

The rest of the Messaging API's account, statistics and rich menu surface, a LIFF server client, typed webhook events,
oversized sends split into batches, a local check for the caps LINE enforces on messages and actions, and seven new MCP
tools. No existing error code, category or method signature changed.

Messaging API 剩下的帳號設定、統計與圖文選單端點、LIFF server 用戶端、強型別的 webhook 事件、超量發送自動分批、
LINE 對訊息與動作的上限在本地檢查,以及七個新的 MCP 工具。既有的錯誤代碼、分類與方法簽章都沒有變。

### Added

- **`Ozakboy.Line` — webhook endpoint, account linking and message content.** `GetWebhookEndpointAsync`,
  `SetWebhookEndpointAsync` and `TestWebhookEndpointAsync` read, change and test the webhook address; the address must
  be https and at most 500 characters, checked locally. A test whose far end answers non-2xx is still a successful
  call — read `LineWebhookTestResult.Success`. `IssueLinkTokenAsync` issues the link token for account linking,
  `GetMessageContentPreviewAsync` downloads the preview of an image or video, and
  `GetMessageContentTranscodingStatusAsync` reports whether a video is ready; a status string it does not know fails
  as `line.api.invalid_response`.
  **`Ozakboy.Line` — webhook 位址、帳號連結與訊息內容。** `GetWebhookEndpointAsync`、`SetWebhookEndpointAsync` 與
  `TestWebhookEndpointAsync` 讀取、修改與測試 webhook 位址;位址必須是 https 且不超過 500 字元,本地檢查。
  測試時對方伺服器沒回 2xx,呼叫本身仍算成功 —— 要看 `LineWebhookTestResult.Success`。
  `IssueLinkTokenAsync` 核發帳號連結用的 link token,`GetMessageContentPreviewAsync` 下載圖片或影片的縮圖,
  `GetMessageContentTranscodingStatusAsync` 回報影片轉檔是否完成;不認得的狀態字串以
  `line.api.invalid_response` 失敗。

- **`Ozakboy.Line` — LIFF.** `ILineLiffClient` (`AddAsync`, `UpdateAsync`, `GetAllAsync`, `DeleteAsync`) manages the
  LIFF apps of a LINE Login channel, registered with either `AddLineLiff` overload and configured through
  `LineLiffOptions`. It runs on its own named `HttpClient` (`LineHttpClientNames.Liff`) with the **Login channel's**
  token, not the Messaging API's. `UpdateAsync` sends only the fields that are set and never the `liffId`;
  `GetAllAsync` turns a 404 into a successful empty list. Blank credentials fail as `line.not_configured` without
  sending anything, and a malformed app as `line.validation.invalid_liff_app`.
  **`Ozakboy.Line` — LIFF。** `ILineLiffClient`(`AddAsync`、`UpdateAsync`、`GetAllAsync`、`DeleteAsync`)管理
  一個 LINE Login 頻道下的 LIFF 應用程式,以 `AddLineLiff` 的兩個多載註冊、`LineLiffOptions` 設定。它走自己的
  具名 `HttpClient`(`LineHttpClientNames.Liff`),用的是 **Login 頻道**的權杖,不是 Messaging API 的。
  `UpdateAsync` 只送有值的欄位、絕不送 `liffId`;`GetAllAsync` 把 404 當成成功的空清單。憑證空白以
  `line.not_configured` 失敗且不送出,內容不合規格是 `line.validation.invalid_liff_app`。

- **`Ozakboy.Line` — statistics and aggregation units.** `GetMessageDeliveryCountAsync(type, date)` reads one
  channel's delivered count for one day (LINE counts days in JST; anything but `ready` leaves `Success` null),
  `GetMessageEventInsightAsync(requestId)` the engagement of one send, and `GetMessageEventInsightByUnitAsync` that
  of a unit over a range of at most 30 days (`from` not after `to`, else `line.validation.invalid_date_range`).
  `LinePushOptions.CustomAggregationUnits` and the narrowcast options tag a send with a unit — at most one per
  request, at most 30 letters, digits or underscores, checked locally as `line.validation.invalid_aggregation_unit`;
  `GetAggregationUnitUsageAsync` and `GetAggregationUnitNamesAsync` report the units in use.
  **`Ozakboy.Line` — 統計與統計單位。** `GetMessageDeliveryCountAsync(type, date)` 讀某管道某一天的送達數
  (LINE 以 JST 計日;狀態不是 `ready` 時 `Success` 為 null),`GetMessageEventInsightAsync(requestId)` 讀單次發送
  的互動統計,`GetMessageEventInsightByUnitAsync` 讀某個統計單位在最多 30 天區間內的統計(`from` 不得晚於
  `to`,否則 `line.validation.invalid_date_range`)。`LinePushOptions.CustomAggregationUnits` 與分眾推播選項
  替一次發送標上統計單位 —— 每次請求最多 1 個、最多 30 個英數字元或底線,本地檢查,違反為
  `line.validation.invalid_aggregation_unit`;`GetAggregationUnitUsageAsync` 與
  `GetAggregationUnitNamesAsync` 回報用了哪些單位。

- **`Ozakboy.Line` — rich menu batch operations.** `ReplaceOrUnlinkRichMenusInBatchAsync` takes 1 to 1000
  `LineRichMenuBatchOperation`s (`Link`, `Unlink`, `UnlinkAll`) and returns the request id from `X-Line-Request-Id`;
  `ValidateRichMenuBatchAsync` checks them without running, and `GetRichMenuBatchProgressAsync` reads the phase. An
  empty or oversized list fails locally as `line.validation.invalid_rich_menu_batch`.
  **`Ozakboy.Line` — 圖文選單批次作業。** `ReplaceOrUnlinkRichMenusInBatchAsync` 收 1 到 1000 個
  `LineRichMenuBatchOperation`(`Link`、`Unlink`、`UnlinkAll`),回 `X-Line-Request-Id` 標頭裡的請求識別碼;
  `ValidateRichMenuBatchAsync` 只驗不執行,`GetRichMenuBatchProgressAsync` 讀階段。空清單或超量在本地以
  `line.validation.invalid_rich_menu_batch` 失敗。

- **`Ozakboy.Line` — bulk send.** `PushManyAsync` and `MulticastManyAsync` split an oversized send into batches of
  5 messages and 500 recipients and send them **in order**, stopping at the first failure; the error keeps that
  batch's code and category and adds `sentBatches` and `failedBatchIndex` (`LineBulkSendErrorDataKeys`). The whole
  input is validated before the first batch goes out. With a `RetryKey`, each batch gets its own key from
  `LineBulkSendRetryKey.Derive`, so retrying the whole call cannot duplicate a batch that already went out; without
  one nothing is retried. Zero messages fail as `too_many_messages` and zero recipients as `line.validation.no_recipients`.
  There is deliberately no `ReplyManyAsync`: a reply token is single-use and expires.
  **`Ozakboy.Line` — 超量發送。** `PushManyAsync` 與 `MulticastManyAsync` 把超量的發送切成每批 5 則訊息、
  500 位收件人,**依序**送出,第一批失敗即停;錯誤保留該批的代碼與分類,並附上 `sentBatches` 與
  `failedBatchIndex`(`LineBulkSendErrorDataKeys`)。整個輸入先驗證,通過才送第一批。給了 `RetryKey` 時,
  每一批由 `LineBulkSendRetryKey.Derive` 推導出自己的鍵,整個呼叫重試時不會重複已經送出的批次;沒給就不重試。
  零則訊息是 `too_many_messages`,零位收件人是 `line.validation.no_recipients`。刻意沒有 `ReplyManyAsync`:
  回覆權杖只能用一次而且會過期。

- **`Ozakboy.Line` — typed webhook fields.** `LineWebhookEvent` gained `Joined`, `Left`, `Beacon`, `Unsend`,
  `Link` and `Membership`; `LineWebhookMessage` gained `Emojis`, `Mention`, `ImageSet`, `QuotedMessageId`,
  `MarkAsReadToken`, `StickerResourceType` and `Keywords`; and `LineWebhookBeaconTypes`, `LineWebhookLinkResults`,
  `LineWebhookMembershipTypes` and `LineWebhookEventTypes.Membership` name the wire strings.
  **`Ozakboy.Line` — webhook 強型別欄位。** `LineWebhookEvent` 多了 `Joined`、`Left`、`Beacon`、`Unsend`、`Link`
  與 `Membership`;`LineWebhookMessage` 多了 `Emojis`、`Mention`、`ImageSet`、`QuotedMessageId`、
  `MarkAsReadToken`、`StickerResourceType` 與 `Keywords`;`LineWebhookBeaconTypes`、`LineWebhookLinkResults`、
  `LineWebhookMembershipTypes` 與 `LineWebhookEventTypes.Membership` 給這些字串取了名字。

- **`Ozakboy.Line` — emoji and textV2.** `TextMessage.Emojis` (`LineTextEmoji`) places LINE emoji by index, and the
  new `TextV2Message` writes `{key}` placeholders resolved by `LineTextSubstitution.Mention`, `MentionAll` and
  `Emoji`, so positions no longer shift when a surrogate pair precedes them. Every `{key}` must exist in the
  substitution and every key must be referenced at least once.
  **`Ozakboy.Line` — emoji 與 textV2。** `TextMessage.Emojis`(`LineTextEmoji`)以索引放 LINE emoji;新的
  `TextV2Message` 寫 `{key}` 佔位符,由 `LineTextSubstitution.Mention`、`MentionAll` 與 `Emoji` 解析,位置不會
  因為前面有代理對而偏掉。每個 `{key}` 必須在 substitution 裡,每個鍵至少要被引用一次。

- **`Ozakboy.Line` — local validation.** Text and textV2 at most 5000 characters, alt text 400, location title and
  address 100, media URLs https and at most 2000, action labels 20 (imagemap 50, image carousel 12), postback data
  300, a uri-scheme allow-list, `#RRGGBB` colours. A violation fails as `line.validation.invalid_message` or
  `line.validation.invalid_action` and sends nothing; `RawMessage` and `RawAction` are not checked. Every rich menu
  area's action is now checked too, in `CreateRichMenuAsync`, `ValidateRichMenuAsync` and `ReplaceRichMenuAsync`,
  with the area named in the message (`richMenu.areas[2]`); `LineRichMenu.Validate()` is public.
  **`Ozakboy.Line` — 本地驗證。** 文字與 textV2 至多 5000 字元、altText 400、位置的標題與地址 100、媒體網址
  須 https 且至多 2000、動作標籤 20(圖片地圖 50、圖片輪播 12)、postback data 300、uri 協定白名單、
  `#RRGGBB` 色碼。違反時以 `line.validation.invalid_message` 或 `line.validation.invalid_action` 失敗且不送出;
  `RawMessage` 與 `RawAction` 不驗。圖文選單每個區塊的動作現在也會檢查
  (`CreateRichMenuAsync`、`ValidateRichMenuAsync`、`ReplaceRichMenuAsync`),訊息裡指出是哪個區塊
  (`richMenu.areas[2]`);`LineRichMenu.Validate()` 是公開的。

- **`Ozakboy.Line.Mcp` — seven tools.** `line_get_webhook_info`, `line_test_webhook`, `line_get_delivery_stats`
  (all four channels for one `yyyy-MM-dd` date; an `unready` channel is reported as it is) and
  `line_get_message_event_insight` are read-only and do not count against the daily cap. `line_list_liff_apps`,
  `line_create_liff_app` and `line_delete_liff_app` manage LIFF apps; when the host has not called `AddLineLiff` they
  answer `line.not_configured`. Listing is read-only; creating and deleting change the account's configuration, so
  like `line_replace_rich_menu` they go through the review queue (new outbox kinds `LiffCreate` and `LiffDelete`,
  executed on approval; direct mode executes first and records afterwards) and count against the daily cap, with a
  log line on execution; approving one without `AddLineLiff` marks it `Failed` as `line.not_configured`. `line_send_push`, `line_send_multicast` and
  `line_send_broadcast` take an optional `customAggregationUnit`, checked when proposed and stored with the outbox
  item; items queued by 0.2.0 approve as before.
  **`Ozakboy.Line.Mcp` — 七個工具。** `line_get_webhook_info`、`line_test_webhook`、`line_get_delivery_stats`
  (某個 `yyyy-MM-dd` 日期四種管道一次回,`unready` 的管道如實回報)與 `line_get_message_event_insight`
  都是唯讀,不計每日額度。`line_list_liff_apps`、`line_create_liff_app` 與 `line_delete_liff_app` 管理 LIFF
  應用程式;宿主沒呼叫 `AddLineLiff` 時回 `line.not_configured`。查詢唯讀;建立與刪除改的是帳號設定,
  所以與 `line_replace_rich_menu` 一樣走待審佇列(新的待發種類 `LiffCreate` 與 `LiffDelete`,核准時才執行;
  直接模式先執行再記錄)並計入每日上限,執行時寫一行日誌;未註冊 `AddLineLiff` 時核准會標為 `Failed`
  (`line.not_configured`)。`line_send_push`、`line_send_multicast` 與 `line_send_broadcast` 多了
  選填的 `customAggregationUnit`,提出時檢查、隨待發項目一起存;0.2.0 排進佇列的項目照常核准。

- **New error codes.** `line.validation.invalid_message`, `line.validation.invalid_action`,
  `line.validation.invalid_webhook_endpoint`, `line.validation.invalid_liff_app`,
  `line.validation.invalid_date_range`, `line.validation.invalid_aggregation_unit`,
  `line.validation.invalid_rich_menu_batch` and `line.validation.no_recipients`; `LineMessagingLimits` gained the
  matching constants. Existing codes are untouched.
  **新錯誤代碼。** `line.validation.invalid_message`、`line.validation.invalid_action`、
  `line.validation.invalid_webhook_endpoint`、`line.validation.invalid_liff_app`、
  `line.validation.invalid_date_range`、`line.validation.invalid_aggregation_unit`、
  `line.validation.invalid_rich_menu_batch` 與 `line.validation.no_recipients`;`LineMessagingLimits` 加上對應
  的常數。既有代碼不動。

### Fixed

- **Serialising a concrete message or action type directly.** `JsonSerializer.Serialize(new TextMessage("x"))`
  infers `TextMessage` as the type argument, and the `[JsonConverter]` on `LineMessage` is not inherited, so it fell
  back to reflection and wrote PascalCase JSON with no error. Every concrete `LineMessage` and `LineAction` now
  carries a converter factory, and the output matches serialising it as the base type.
  **直接以具體型別序列化訊息或動作。** `JsonSerializer.Serialize(new TextMessage("x"))` 推導出的型別參數是
  `TextMessage`,而 `LineMessage` 上的 `[JsonConverter]` 不會被繼承,所以它退回反射、寫出 PascalCase 的 JSON
  而且沒有任何錯誤。現在每個具體的 `LineMessage` 與 `LineAction` 都掛了轉換器工廠,輸出與以基底型別序列化一致。

### Notes

- **Contract behaviour added in this release.** `ILineLiffClient.GetAllAsync` treats 404 as a successful empty
  list (the third 404-as-none, after the two rich menu id lookups); every other status still fails with its
  category kept. `TestWebhookEndpointAsync` succeeds even when the far end does not answer 2xx. A bulk send sends
  batches in order, stops at the first failure, and derives each batch's retry key as the first 16 bytes of
  SHA-256 over the key's 16 bytes and the 4-byte big-endian batch index, with the UUID version 5 and RFC 4122
  variant bits set — a single batch derives one too, and no key means no retry. The `line_*` names of the seven new
  MCP tools are a contract like the rest.
  **本版新增的契約行為。** `ILineLiffClient.GetAllAsync` 把 404 當成成功的空清單(繼兩個圖文選單識別碼
  查詢之後的第三個「404 當成沒有」);其他狀態碼仍是失敗,分類保留。`TestWebhookEndpointAsync` 在對方伺服器
  沒回 2xx 時呼叫本身仍成功。分批送出依序送、第一批失敗即停,每批的重試鍵是「鍵的 16 位元組加批次索引 4 位元組
  (big-endian)」做 SHA-256 取前 16 位元組,再設上 UUID v5 與 RFC 4122 的位元 —— 單批也推導,沒給鍵就不重試。
  七個新 MCP 工具的 `line_*` 名稱與其他工具一樣是契約。

## [0.2.0] - 2026-10-27

Two more message types, the rest of the Messaging API's chat, audience and insight surface, and a local check for
every new cap LINE enforces. No existing error code, category or method signature changed.

再加兩種訊息型別、Messaging API 剩下的聊天、受眾與洞察端點,以及每一條 LINE 新上限的本地檢查。
既有的錯誤代碼、分類與方法簽章都沒有變。

### Added

- **`Ozakboy.Line` — template and imagemap messages.** `TemplateMessage` wraps one of `ButtonsTemplate`,
  `ConfirmTemplate`, `CarouselTemplate` (with `CarouselColumn`) or `ImageCarouselTemplate` (with
  `ImageCarouselColumn`); `ImagemapMessage` carries `ImagemapUriAction` and `ImagemapMessageAction` areas and an
  optional `LineImagemapVideo`, with the base width fixed at 1040 so the constructor takes the height alone. Their
  caps — 4 buttons, exactly 2 confirm actions, 10 columns of at most 3 actions that must match across columns,
  50 imagemap areas — are checked on the caller's machine and a call that breaks one sends nothing. Every
  `LineMessage` now has a public `Validate()`, which the client runs per message before every send, and a
  `Sender` (`LineMessageSender`: `name`, `iconUrl`) written only when set; `RawMessage` ignores both, as it does
  the quick reply. `VideoMessage` gained `TrackingId`, and `LineWebhookEvent.VideoPlayComplete.TrackingId` reads
  it back from a `videoPlayComplete` event.
  **`Ozakboy.Line` — 範本與圖片地圖訊息。** `TemplateMessage` 包 `ButtonsTemplate`、`ConfirmTemplate`、
  `CarouselTemplate`(配 `CarouselColumn`)或 `ImageCarouselTemplate`(配 `ImageCarouselColumn`)其中之一;
  `ImagemapMessage` 帶 `ImagemapUriAction` 與 `ImagemapMessageAction` 兩種區域與可選的 `LineImagemapVideo`,
  底圖寬度固定 1040,建構子只收高度。上限 —— 4 個按鈕、確認範本恰好 2 個動作、10 欄且每欄最多 3 個動作
  並各欄一致、50 塊圖片地圖區域 —— 在呼叫端的機器上檢查,違反的呼叫一個請求都不送。每個 `LineMessage`
  多了公開的 `Validate()`(用戶端每次送出前逐則呼叫)與有值才輸出的 `Sender`(`LineMessageSender`:
  `name`、`iconUrl`);`RawMessage` 與快速回覆同理,兩者都忽略。`VideoMessage` 多了 `TrackingId`,
  `LineWebhookEvent.VideoPlayComplete.TrackingId` 從 `videoPlayComplete` 事件把它讀回來。

- **`Ozakboy.Line` — followers, groups and rooms.** `GetFollowerIdsAsync` pages the follower list with `start`
  and `limit`; groups get `GetGroupSummaryAsync`, `GetGroupMemberCountAsync`, `GetGroupMemberIdsAsync`,
  `LeaveGroupAsync` and `GetGroupMemberProfileAsync`, rooms the same minus the summary. Both member lists and
  the follower list come back as `LineUserIdsPage`, although LINE names the field `memberIds` in one and
  `userIds` in the other. `StartLoadingAnimationAsync` shows the typing animation for 5 to 60 seconds in steps of
  5, checked locally; `MarkAsReadAsync` writes the nested `chat.userId` LINE asks for.
  **`Ozakboy.Line` — 好友、群組與聊天室。** `GetFollowerIdsAsync` 以 `start` 與 `limit` 分頁列好友;群組有
  `GetGroupSummaryAsync`、`GetGroupMemberCountAsync`、`GetGroupMemberIdsAsync`、`LeaveGroupAsync` 與
  `GetGroupMemberProfileAsync`,聊天室除了摘要以外相同。兩種成員清單與好友清單都以 `LineUserIdsPage` 回來,
  雖然 LINE 一邊叫 `memberIds`、一邊叫 `userIds`。`StartLoadingAnimationAsync` 顯示 5 到 60 秒、5 的倍數的
  輸入中動畫(本地檢查);`MarkAsReadAsync` 寫出 LINE 要的巢狀 `chat.userId`。

- **`Ozakboy.Line` — message validation.** `ValidateMessagesAsync(LineMessageValidationTarget, messages)` and
  its raw-JSON twin post to LINE's `validate/{push|multicast|broadcast|reply|narrowcast}` endpoints, which check
  the message objects without sending anything or using quota. Local caps are checked first, and LINE's 400 comes
  back through `LineApiErrorMapper` with the offending field in `lineDetails`.
  **`Ozakboy.Line` — 訊息驗證。** `ValidateMessagesAsync(LineMessageValidationTarget, messages)` 與它的
  原始 JSON 版本打 LINE 的 `validate/{push|multicast|broadcast|reply|narrowcast}` 端點,只驗訊息物件、
  不送出、不計額度。本地上限先擋,LINE 的 400 經 `LineApiErrorMapper` 回來,出錯的欄位在 `lineDetails`。

- **`Ozakboy.Line` — narrowcast and audiences.** `NarrowcastAsync` sends to a subset of friends and returns the
  request id from the `X-Line-Request-Id` header; `LineNarrowcastOptions` takes the recipient and demographic
  trees as `JsonElement`, with `LineNarrowcastRecipient.Audience` / `Redelivery` / `And` / `Or` / `Not` building
  the common recipient shapes, plus the limit, the notification switch and a retry key with the same meaning as a
  push's. `GetNarrowcastProgressAsync` reads the phase and counts. Upload audiences get
  `CreateUploadAudienceGroupAsync`, `AddAudienceGroupMembersAsync` (a PUT, up to 10 000 users per call, checked
  locally), `GetAudienceGroupAsync`, `GetAudienceGroupListAsync` (page from 1, size 1 to 40) and
  `DeleteAudienceGroupAsync`.
  **`Ozakboy.Line` — 分眾推播與受眾。** `NarrowcastAsync` 送給一部分好友,回 `X-Line-Request-Id` 標頭裡的
  請求識別碼;`LineNarrowcastOptions` 以 `JsonElement` 收收件對象與屬性篩選的運算樹,
  `LineNarrowcastRecipient.Audience` / `Redelivery` / `And` / `Or` / `Not` 組常用的收件對象,另有人數上限、
  通知開關與語意同推播的重試鍵。`GetNarrowcastProgressAsync` 讀階段與人數。上傳型受眾有
  `CreateUploadAudienceGroupAsync`、`AddAudienceGroupMembersAsync`(PUT,單次最多 10,000 人,本地檢查)、
  `GetAudienceGroupAsync`、`GetAudienceGroupListAsync`(頁碼從 1 起、每頁 1 到 40)與
  `DeleteAudienceGroupAsync`。

- **`Ozakboy.Line` — insights.** `GetMessageDeliveryInsightAsync(date)`, `GetFollowersInsightAsync(date)` and
  `GetDemographicInsightAsync()` read the message delivery counts, the follower figures and the friend
  demographics. Dates are written as `yyyyMMdd` in the invariant culture, and a status other than `ready` leaves
  every number `null` rather than zero.
  **`Ozakboy.Line` — 成效洞察。** `GetMessageDeliveryInsightAsync(date)`、`GetFollowersInsightAsync(date)` 與
  `GetDemographicInsightAsync()` 讀訊息傳送數、好友數與好友屬性分布。日期以不變文化寫成 `yyyyMMdd`,
  狀態不是 `ready` 時所有數字是 `null` 而不是 0。

- **New error codes and caps.** `line.validation.invalid_template`, `line.validation.invalid_imagemap`,
  `line.validation.invalid_loading_seconds`, `line.validation.invalid_page_size` and
  `line.validation.too_many_audience_members`; `LineMessagingLimits` gained the matching constants. Existing codes
  are untouched.
  **新錯誤代碼與上限。** `line.validation.invalid_template`、`line.validation.invalid_imagemap`、
  `line.validation.invalid_loading_seconds`、`line.validation.invalid_page_size` 與
  `line.validation.too_many_audience_members`;`LineMessagingLimits` 加上對應的常數。既有代碼不動。

- **`Ozakboy.Line.Mcp`.** `line_send_push`, `line_send_multicast` and `line_send_broadcast` were confirmed to
  accept template and imagemap JSON in `messagesJson` verbatim, with tests; no tool was added or renamed.
  **`Ozakboy.Line.Mcp`。** 確認 `line_send_push`、`line_send_multicast` 與 `line_send_broadcast` 的
  `messagesJson` 對範本與圖片地圖 JSON 原樣收下,並補上測試;沒有新增或改名任何工具。

### Changed

- **Documentation only; no code or behaviour change.** `CLAUDE.md`'s directory map now matches the tree: the
  `Actions/` folder holds nine concrete actions plus `RawAction` (it said four), and `LineQuickReply`,
  `LineRichMenuAlias`, `LineRichMenuReplaceOptions`, `LineWebhookContentProvider` and `ILineMcpOutboxService` are
  listed where they live. The `Ozakboy.Line.Mcp` csproj comment on CA1848 and CA2007 was rewritten to say what is
  actually true: neither rule is in `NoWarn` — the package has no logging at all, so CA1848 never fires, and
  every `await` carries `.ConfigureAwait(false)`, so CA2007 is satisfied rather than suppressed. No rule was
  relaxed.
  **只改文件,程式碼與行為不變。** `CLAUDE.md` 的目錄結構改成與實際檔案一致:`Actions/` 是九種具體動作加
  `RawAction`(原本寫四種),並補列 `LineQuickReply`、`LineRichMenuAlias`、`LineRichMenuReplaceOptions`、
  `LineWebhookContentProvider` 與 `ILineMcpOutboxService`。`Ozakboy.Line.Mcp` csproj 裡關於 CA1848 與
  CA2007 的註解改寫成實況:兩條都不在 `NoWarn` —— 本套件完全沒有記錄,CA1848 根本不會觸發;
  每個 `await` 都接了 `.ConfigureAwait(false)`,CA2007 是被滿足而不是被壓下來。沒有放寬任何規則。

### Notes

- **The new caps are contracts, like the old ones.** They are checked before sending and a call that breaks one
  sends nothing: LINE rejects the whole message and its 400 names no field, so a local failure that says how many
  there were is the better one to get.
  **新上限與舊上限一樣是契約。** 送出前檢查,違反的呼叫一個請求都不送:LINE 是整則退回而且 400 不指名欄位,
  本地說得出實際數量的失敗才是比較好的那一個。

- **A narrowcast is asynchronous.** A 2xx means LINE accepted it; `GetNarrowcastProgressAsync` says whether it
  went out and to how many people.
  **分眾推播是非同步的。** 2xx 只代表 LINE 收下了,有沒有送出、送給幾個人要看 `GetNarrowcastProgressAsync`。

## [0.1.0] - 2026-09-15

First release. LINE Login, the Messaging API, and webhooks for .NET, with an ASP.NET Core authentication scheme
and webhook endpoint on top.

第一版。.NET 的 LINE Login、Messaging API 與 Webhook,上面再疊一套 ASP.NET Core 的認證方案與 webhook 端點。

### Added

- **`Ozakboy.Line` — LINE Login.** `ILineLoginClient` covers the whole flow: an authorization URL carrying PKCE,
  a nonce, `bot_prompt`, `ui_locales`, forced consent and the auto-login switches; the code exchange, refresh and
  revoke; access token and id_token verification; the profile, userinfo and friendship endpoints; and
  `CompleteLoginAsync`, which runs the exchange, the profile lookup, the friendship lookup and id_token
  validation as one call. `LinePkce` produces RFC 7636 verifiers and S256 challenges.
  `LineIdTokenValidator` verifies an id_token locally against the channel secret — signature, issuer, audience,
  expiry and nonce, each with its own error code — using `HMACSHA256` and `CryptographicOperations.FixedTimeEquals`
  from the BCL, with no JWT library.
  **`Ozakboy.Line` — LINE Login。** `ILineLoginClient` 涵蓋整個流程:帶 PKCE、nonce、`bot_prompt`、
  `ui_locales`、強制同意與自動登入開關的授權網址;換權杖、續期與撤銷;存取權杖與 id_token 的驗證;
  個人檔案、userinfo 與好友狀態端點;以及把換權杖、查檔案、查好友、驗 id_token 併成一次呼叫的
  `CompleteLoginAsync`。`LinePkce` 產生 RFC 7636 的 verifier 與 S256 challenge。
  `LineIdTokenValidator` 以 channel secret 在本地驗 id_token —— 簽章、發行者、對象、到期與 nonce,
  各有各的錯誤代碼 —— 用的是 BCL 的 `HMACSHA256` 與 `CryptographicOperations.FixedTimeEquals`,
  不引入任何 JWT 函式庫。

- **`Ozakboy.Line` — the Messaging API.** `ILineMessagingClient` covers push, multicast, broadcast and reply
  (each also in a text-only and a raw-JSON form), the message quota and its consumption, bot info, a friend's
  profile, message content downloads, and the full rich menu surface: create, upload image, list, read, delete,
  set and clear the default, and link, unlink and read a user's menu. Messages are modelled as `TextMessage`,
  `ImageMessage`, `VideoMessage`, `AudioMessage`, `LocationMessage`, `StickerMessage` and `FlexMessage`, with
  `RawMessage` as the escape hatch for anything LINE adds later; actions as `UriAction`, `MessageAction`,
  `PostbackAction` and `RawAction`. Every outgoing body is written field by field rather than reflected from
  property names.
  **`Ozakboy.Line` — Messaging API。** `ILineMessagingClient` 涵蓋推播、群發、廣播與回覆(各自另有純文字與
  原始 JSON 兩種形式)、推播額度與已用量、機器人資訊、好友的個人檔案、訊息內容下載,以及整組圖文選單:
  建立、上傳圖片、列表、查詢、刪除、設定與清除預設,以及連結、解除連結與查詢單一使用者的選單。
  訊息建模為 `TextMessage`、`ImageMessage`、`VideoMessage`、`AudioMessage`、`LocationMessage`、
  `StickerMessage` 與 `FlexMessage`,並以 `RawMessage` 作為 LINE 日後新增項目的逃生口;
  動作為 `UriAction`、`MessageAction`、`PostbackAction` 與 `RawAction`。送出的內容一律逐欄位寫出,
  不靠反射轉屬性名。

- **`Ozakboy.Line` — webhooks.** `LineWebhookSignature` computes and verifies `X-Line-Signature` over the raw
  request bytes in fixed time, answering `false` — never an exception — for a missing header, a blank secret or a
  signature that is not base64. `LineWebhookParser` turns a body into events, refusing nothing: an unfamiliar
  event type or an unmodelled field still arrives, with its original JSON in `LineWebhookEvent.Raw`.
  **`Ozakboy.Line` — Webhook。** `LineWebhookSignature` 對原始請求位元組計算並以定時比較驗證
  `X-Line-Signature`,標頭缺漏、密鑰空白或簽章不是合法 base64 時一律回 `false` 而非擲出例外。
  `LineWebhookParser` 把內容解析成事件,不擋任何東西:沒見過的事件型別或沒建模的欄位照樣送達,
  原始 JSON 留在 `LineWebhookEvent.Raw`。

- **`Ozakboy.Line.AspNetCore` — the authentication scheme.** `AddLineLogin()` on `AuthenticationBuilder`
  registers a LINE Login scheme built on the first-party `OAuthHandler`: PKCE on by default, a per-sign-in nonce
  carried through the OAuth state and checked against the id_token, `bot_prompt` for the add-friend flow, profile
  claims, an optional friendship claim, and local id_token validation that fails the whole sign-in when it does
  not verify. `MapLineWebhook()` maps an endpoint that verifies before parsing — 401 on a bad signature, 400 on
  an unparsable body — and isolates each event's handler so one failure does not make LINE redeliver the batch.
  **`Ozakboy.Line.AspNetCore` — 認證方案。** `AuthenticationBuilder` 上的 `AddLineLogin()` 註冊一個建立在
  官方 `OAuthHandler` 之上的 LINE Login 方案:PKCE 預設開啟、每次登入的 nonce 隨 OAuth state 帶出去再與
  id_token 比對、`bot_prompt` 加好友引導、個人檔案宣告、可選的好友狀態宣告,以及驗不過就讓整個登入失敗的
  本地 id_token 驗證。`MapLineWebhook()` 掛上一個先驗簽再解析的端點 —— 簽章不對回 401、內容讀不懂回 400
  —— 並隔離每個事件的處理常式,一個失敗不會讓 LINE 重送整批。

- **`Ozakboy.Line` — quick replies and the full action surface.** `LineQuickReply` and `LineQuickReplyItem`
  replace the raw `JsonElement` that `LineMessage.QuickReply` used to be, with the thirteen-button cap enforced
  before anything is sent — LINE rejects the whole message rather than showing the first thirteen. Actions now
  cover LINE's entire set: `DatetimePickerAction`, `CameraAction`, `CameraRollAction`, `LocationAction`,
  `ClipboardAction` and `RichMenuSwitchAction` join the existing four, `UriAction` gained `AltUriDesktop` for
  addresses only a phone understands, and `PostbackAction` gained `InputOption` and `FillInText`.
  **`Ozakboy.Line` — 快速回覆與完整的動作型別。** `LineQuickReply` 與 `LineQuickReplyItem` 取代了
  `LineMessage.QuickReply` 原本的 `JsonElement`,13 顆按鈕的上限在送出前就檢查 ——
  超量時 LINE 是整則訊息退回,不是只顯示前 13 個。動作補齊 LINE 全部型別:
  `DatetimePickerAction`、`CameraAction`、`CameraRollAction`、`LocationAction`、`ClipboardAction`、
  `RichMenuSwitchAction` 加入既有的四種,`UriAction` 多了給桌機用的 `AltUriDesktop`,
  `PostbackAction` 多了 `InputOption` 與 `FillInText`。

- **`Ozakboy.Line` — message templates.** `LineMessageTemplate` stores the JSON of a message array rather than a
  piece of plain text, so images, Flex layouts and quick replies all fit into a template.
  `LineTemplateVariables.Extract` finds its `{{variable}}` placeholders and `LineTemplateRenderer` substitutes
  them, escaping every value for JSON first — without which one quotation mark in a display name breaks the whole
  document. `ILineTemplateStore` ships with in-memory and JSON-file implementations, the latter writing
  atomically through a temporary file and serialising reads and writes behind one lock.
  **`Ozakboy.Line` — 訊息範本。** `LineMessageTemplate` 存的是訊息陣列的 JSON 而不是一段純文字,
  圖片、Flex 版面與快速回覆因此都能存進範本。`LineTemplateVariables.Extract` 找出 `{{變數}}` 佔位符,
  `LineTemplateRenderer` 代入它們,而且值一律先做 JSON 跳脫 ——
  少了這一步,一個暱稱裡的引號就足以把整份 JSON 弄壞。`ILineTemplateStore` 附記憶體與 JSON 檔兩種實作,
  後者寫入原子化(先寫暫存檔再換檔),讀寫共用一把鎖。

- **`Ozakboy.Line` — keyword auto reply.** A rule is data rather than code: `LineAutoReplyRule` goes into a store
  and can be edited from an admin page. Six match modes — `Exact`, `StartsWith`, `Contains`, `Regex`, plus
  `Follow` for the welcome message and `Fallback` for anything no rule matched — are ordered by priority and then
  by how specific the match is, so one loose `Contains` cannot quietly swallow a pile of precise `Exact` rules.
  Regular expressions run under a 100-millisecond cap and a timeout counts as no match rather than throwing.
  `MapLineWebhook` gained an overload taking `LineWebhookEndpointOptions`, whose `AutoReply` runs the rules
  before the handler and leaves the outcome in `HttpContext.Items`.
  **`Ozakboy.Line` — 關鍵字自動回覆。** 規則是資料而不是程式碼:`LineAutoReplyRule` 存進 store,
  由後台編輯。六種比對方式 —— `Exact`、`StartsWith`、`Contains`、`Regex`,加上歡迎訊息用的 `Follow`
  與沒有規則命中時用的 `Fallback` —— 先依優先序、同分再依明確程度排序,
  一條寬鬆的 `Contains` 因此吃不掉一堆精準的 `Exact`。正規表示式的比對有 100 毫秒上限,
  逾時視為不符而不是擲出例外。`MapLineWebhook` 多了一個收 `LineWebhookEndpointOptions` 的多載,
  它的 `AutoReply` 會在處理常式之前跑規則,結果放進 `HttpContext.Items`。

- **`Ozakboy.Line` — rich menu replacement, aliases and bulk links.** `ReplaceRichMenuAsync` runs create, upload,
  set-as-default, repoint-the-alias and delete-the-old-menu as one call, with deliberately asymmetric failure
  handling: a failed image upload deletes the menu just created, while a failed deletion of the old menu is only
  logged. Aliases get create, update, delete, read and list; `LinkRichMenuToUsersAsync` and
  `UnlinkRichMenuFromUsersAsync` cover the bulk endpoints up to 500 users, and `ValidateRichMenuAsync` checks a
  definition without creating anything.
  **`Ozakboy.Line` — 圖文選單以新換舊、別名與批次連結。** `ReplaceRichMenuAsync` 把建立、上傳圖片、
  設預設、指向別名、刪舊選單串成一次呼叫,失敗處理刻意不對稱:圖片上傳失敗會刪掉剛建的新選單,
  刪舊選單失敗則只記錄。別名有建立、更新、刪除、查詢與列表;`LinkRichMenuToUsersAsync` 與
  `UnlinkRichMenuFromUsersAsync` 對應批次端點(單次 500 人),`ValidateRichMenuAsync` 驗定義而不建立。

- **`Ozakboy.Line.AspNetCore` — `PublicOrigin`.** Naming the site's public address makes `redirect_uri` come from
  it rather than from the incoming request, at both the authorisation step and the token exchange. Behind a
  reverse proxy that does not set `X-Forwarded-Proto`, the derived address reads `http://` while the LINE
  Developers console has `https://` registered, and LINE — which compares verbatim — answers a 400 that says
  nothing about what differs.
  **`Ozakboy.Line.AspNetCore` — `PublicOrigin`。** 明確指定站台的對外網址之後,
  授權與換權杖兩個階段的 `redirect_uri` 都以它組出來,不再從當前請求推導。
  反向代理沒設 `X-Forwarded-Proto` 時,推導出來的是 `http://` 而後台登記的是 `https://`,
  而 LINE 是逐字比對的,回的 400 一個字都不會說是哪裡不一樣。

- **`Ozakboy.Line.Mcp` — a new package.** MCP tools over the above, so an outside AI can read the account's
  state, draft broadcasts, edit rules and templates, and replace rich menus. The rule is that the AI cannot send:
  in the default Review mode every sending tool writes to an outbox as `PendingReview`, the approve-and-send API
  belongs to the host and is never a tool, and a daily cap limits how much can be queued.
  `UseLineMcpKeyGate()` guards the whole subtree with a key carried in the path, compared in fixed time and
  answering a clean JSON 404 on any failure — 401 or 403 would confirm the endpoint exists.
  `WithLineTools()` adds the same tools to an MCP server a host already has.
  **`Ozakboy.Line.Mcp` — 新套件。** 把上述功能包成 MCP 工具,讓外部 AI 查詢帳號狀態、擬廣播、
  改規則與範本、替換圖文選單。鐵則是 AI 不得直接發送:預設的待審模式下,
  所有送出類工具只寫進待發佇列(`PendingReview`),核准並送出的 API 屬於宿主、永遠不是工具,
  另有每日建立上限。`UseLineMcpKeyGate()` 以路徑上的金鑰罩住整個子樹,定時比較,
  失敗一律回乾淨的 JSON 404 —— 回 401 或 403 等於確認這個端點存在。
  `WithLineTools()` 可把同一組工具加進宿主既有的 MCP server。

### Notes

- **Expected failures are `Result<T>`, not exceptions.** Every `line.*` error code listed in the README is a
  public contract and will not change once published; the category assigned by `Ozakboy.Http` is preserved, so a
  404 stays `NotFound` and a 429 stays `RateLimited`. LINE's own `message` and `details` are folded into the
  error data as `lineMessage` and `lineDetails`.
  **預期之內的失敗是 `Result<T>` 而不是例外。** README 列出的每一個 `line.*` 錯誤代碼都是公開契約,
  發佈後不再更動;`Ozakboy.Http` 判定的分類原封保留,404 仍是 `NotFound`、429 仍是 `RateLimited`。
  LINE 自己的 `message` 與 `details` 折進錯誤資料的 `lineMessage` 與 `lineDetails`。

- **A push is retried only with a retry key.** Without `LinePushOptions.RetryKey` a push goes out exactly once,
  because resending a POST sends a second message. With one, the request carries `X-Line-Retry-Key` — which LINE
  deduplicates on — and the pipeline may retry it.
  **推播只有帶了重試鍵才重試。** 沒有 `LinePushOptions.RetryKey` 的推播只送一次,因為重送 POST 就是多發
  一則訊息。帶了鍵之後請求會附上 `X-Line-Retry-Key`,LINE 以它去重,管線這時才會重試。

- **A Login channel and a Messaging channel are different channels**, with separate credentials and separate
  named HTTP clients. `AddLineLogin` and `AddLineMessaging` register one each.
  **Login channel 與 Messaging channel 是兩個不同的頻道**,憑證分開,具名 HTTP 用戶端也分開;
  `AddLineLogin` 與 `AddLineMessaging` 各註冊一個。

- **An outside AI proposes; a person approves.** `Ozakboy.Line.Mcp` defaults to Review mode, where nothing leaves
  the building until the host calls `ILineMcpOutboxService.ApproveAndSendAsync` — an API that is deliberately not
  exposed as an MCP tool, because a review queue is worth something only while whoever proposes cannot approve.
  Direct mode sends straight away and still writes an outbox record, since without one there is nowhere
  afterwards to find out who sent a message, when, or why.
  **外部 AI 提案,人核准。** `Ozakboy.Line.Mcp` 預設為待審模式,在宿主呼叫
  `ILineMcpOutboxService.ApproveAndSendAsync` 之前什麼都不會送出 —— 那個 API 刻意不做成 MCP 工具,
  因為待審制度的價值只在「提案的一方沒有核准權」時才成立。直接模式會立刻送出,但仍然寫一筆待發紀錄,
  否則事後沒有任何地方查得出訊息是誰、什麼時候、為什麼發的。

- **The MCP package is the one listed exception to the dependency policy.** It takes
  `ModelContextProtocol.AspNetCore`, the official C# SDK maintained by the modelcontextprotocol organisation
  together with Microsoft. MCP is a versioned wire protocol, and a hand-rolled implementation would fall behind
  every revision — visible as a connector that attaches and then lists no tools. The core and integration
  packages are unaffected.
  **MCP 套件是相依政策的唯一明列例外。** 它相依 `ModelContextProtocol.AspNetCore`,
  由 modelcontextprotocol 組織與 Microsoft 共同維護的官方 C# SDK。MCP 是一份有版本的線路協定,
  自己實作等於維護一份會隨協定改版而落後的實作 —— 落後的症狀是連接器連得上但工具清單是空的。
  核心與整合兩個套件不受影響。

[Unreleased]: https://github.com/ozakboy/Ozakboy.Line/compare/v0.6.3...HEAD
[0.6.3]: https://github.com/ozakboy/Ozakboy.Line/compare/v0.6.2...v0.6.3
[0.6.2]: https://github.com/ozakboy/Ozakboy.Line/compare/v0.6.1...v0.6.2
[0.6.1]: https://github.com/ozakboy/Ozakboy.Line/compare/v0.6.0...v0.6.1
[0.6.0]: https://github.com/ozakboy/Ozakboy.Line/compare/v0.5.0...v0.6.0
[0.5.0]: https://github.com/ozakboy/Ozakboy.Line/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/ozakboy/Ozakboy.Line/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/ozakboy/Ozakboy.Line/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/ozakboy/Ozakboy.Line/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/ozakboy/Ozakboy.Line/releases/tag/v0.1.0
