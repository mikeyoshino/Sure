# Sure — API contract สำหรับ UI ปัจจุบัน

วันที่ 1 ธันวาคม 2569 · Contract v1 · ใช้คู่กับ `AGENTS.md`, `ApiErrorCode.cs` และ schema 10 ตารางล่าสุด

## 1. ขอบเขตและข้อสรุป

กำหนด **27 endpoints: 25 สำหรับหน้าจอ/การกลับมาทำรายการต่อ, 1 payment webhook และ 1 endpoint สำหรับเจ้าหน้าที่ตัดสินปัญหา** เป็นสเปกก่อนเขียน backend ไม่ใช่รายงานว่า API เหล่านี้เปิดใช้งานแล้ว

- บัญชีเดียวซื้อและขายได้ ใช้เบอร์โทร + OTP; ผู้ซื้ออ่านลิงก์ได้ก่อนสมัคร
- ผู้ขายสร้าง draft → รูป/ตำหนิ → ราคา → preview → สร้างลิงก์; แก้รูปแยกจากการกดเปิดดูรูป
- สร้างลิงก์ได้ก่อนยืนยันผู้ขายตาม UI ปัจจุบัน แต่ต้องผ่าน seller verification และมีบัญชีรับเงิน verified/active ก่อน checkout และเริ่ม payment
- หน้าติดตามใช้ order aggregate จากข้อตกลงเดิม ไม่เอาสินค้าปัจจุบันไปแทนหลักฐานเก่า
- KYC และการเพิ่มบัญชีใน UI ยังเป็นหน้าเตรียมขั้นตอน จึงยังไม่กำหนด public API รับบัตรประชาชนหรือเลขบัญชีจริง ให้เลือกผู้ให้บริการและรายละเอียด flow ก่อนเพิ่มส่วนนั้น
- รูปแบบชำระในสเปกนี้ใช้ **hosted payment page**: API คืน URL ให้ไปทำ PromptPay/บัตรกับผู้ให้บริการ แล้วกลับมาตรวจสถานะใน Sure ไม่รับ PAN/CVV/ข้อมูลบัตรใน API ของเรา
- ใช้ Stripe เป็น payment adapter อ้างอิงตามแนวคิดเดิม ส่วน gateway โอนเงินผู้ขายและ carrier adapter ยังต้องเลือกตอน implement จึงออกแบบเป็น worker/service interface ไม่แต่งชื่อ webhook/payload ของผู้ให้บริการที่ยังไม่เลือก

อัตราค่าบริการผู้ซื้อ 2%, ผู้ขาย 0%, ตรวจรับ 24 ชั่วโมง และค่า OTP ด้านล่างเป็น **configuration สำหรับรุ่นเริ่มต้นจาก UI** ไม่ใช่ข้อบังคับทางกฎหมาย ทุก order ตรึงค่าที่ตกลงไว้เอง

## 2. ข้อตกลงร่วม

### URL, request และตัวแปร

- Base path `/api/v1`; path ID ใช้ UUID ส่วน `shareToken`, OTP challenge/token และ cursor เป็น opaque string ที่ server ออกให้
- Default request/response `application/json`; รูปใช้ `multipart/form-data`; Stripe webhook ใช้ raw JSON ตาม provider
- JSON property เป็น camelCase; ค่า status/condition ใช้ string ตาม schema เช่น `awaiting_shipment`, `like_new`
- Status ของ products คือ draft/active/reserved/sold/archived; users.accountStatus คือ active/suspended/closed; sellerStatus คือ not_started/pending/verified/rejected; bank verificationStatus คือ pending/verified/rejected; payment.status คือ pending/succeeded/failed/cancelled/refunded ส่วน order และ payout ระบุไว้ใน DTO ด้านล่าง
- เงินทุกช่องลงท้าย `Minor` เป็น integer หน่วยสตางค์ใน THB; 1,500,000 = 15,000.00 บาท ไม่รับทศนิยมหรือยอดเป็นบาทใน API
- ตั้ง application limits ให้ทุกยอดที่ส่ง JSON รวมถึงผล aggregate อยู่ในช่วง safe integer ของ client; C# ใช้ checked integer arithmetic และ validate ยอด/วิธีชำระตาม gateway อีกชั้น ห้ามถือว่า DB bigint ทุกค่าปลอดภัยกับ JavaScript Number
- เวลาเป็น ISO 8601 UTC เช่น `2026-12-01T08:00:00Z`; server เป็นผู้ตั้งเวลาธุรกรรม ไม่รับเวลาชำระ/ส่งถึง/ยืนยันจาก client
- `?` หลังชนิดข้อมูลในตารางหมายถึง nullable; คำว่า optional หมายถึงไม่ต้องส่ง field ส่วน PUT ของสินค้าเป็นการส่งชุดข้อมูลที่แก้ไขได้ครบ โดยส่ง null เมื่อยังไม่มีข้อมูล
- Request DTO ของเราไม่รับ field ที่ไม่ได้ประกาศ เช่น `buyerId`, `sellerId`, `paidAt`, `sellerStatus`, `amountMinor` ใน start-payment; reject unknown fields เป็น `9001` เพื่อกันการเข้าใจผิดเรื่องสิทธิ์
- Server normalize/trim ข้อมูลก่อนตรวจและเปรียบเทียบ retry แต่ไม่แก้ความหมายของข้อความหรือที่อยู่เอง

### Session และ headers

สเปกนี้เลือก **same-origin Web App + secure cookie session** ให้เข้ากับ HTML ปัจจุบัน ไม่ส่ง access token ใน JSON และไม่มี refresh endpoint ที่ไม่จำเป็นกับ flow นี้

| Header / cookie | ใช้เมื่อใด | ข้อกำหนด |
|---|---|---|
| Session cookie | หลัง OTP สมาชิกเดิม หรือสมัครสมาชิกสำเร็จ | HttpOnly, Secure, SameSite=Lax; อายุและการเพิกถอนควบคุมฝั่ง server |
| `X-CSRF-Token` | ทุก POST/PUT/DELETE ของ browser รวม auth | รับจาก bootstrap พร้อม antiforgery cookie; เรียก bootstrap ใหม่หลัง sign-in/sign-out ที่เปลี่ยน identity |
| `Idempotency-Key` | POST เริ่ม payment เท่านั้น | UUID string ที่ client สร้างต่อหนึ่ง attempt; ส่งค่าเดิมเมื่อลอง request เดิมซ้ำ |
| `Stripe-Signature` | Stripe webhook | ตรวจ raw body ด้วย endpoint secret; ไม่ใช้ session/CSRF แทนลายเซ็น |
| `X-Correlation-Id` | Response ที่แอปจัดการ | ตาม log ได้; ไม่เพิ่ม traceId ลง body |
| `Retry-After` | 429 | จำนวนวินาทีก่อนลองใหม่ตาม server |

OTP challenge, registration continuation, session และ rate limiting เป็น auth infrastructure มีอายุและการเพิกถอนเอง ไม่บันทึก OTP อ่านได้ลง `users` และไม่เพิ่ม business table ตามทุก endpoint

### Response และ HTTP

ทุก response ด้านล่างระบุ **ข้อมูลภายใน `data`** เพื่อไม่เขียน envelope ซ้ำ ให้ห่อเสมอ:

```json
{
  "success": true,
  "data": {}
}
```

เมื่อผิดเงื่อนไขหรือเกิด system error:

```json
{
  "success": false,
  "code": 1001
}
```

ไม่มี message/data/null ใน failure; UI map ข้อความสั้นจาก code และยังใช้ validation ใต้ช่องกรอกได้ กรณีหลาย field ผิด คืนรหัสแรกตามลำดับ validator ที่แน่นอน: shape → required fields ตามลำดับ DTO → ownership → state → business rules

แยก missing/null/type ผิดของ required field เป็น 9001 เสมอ ส่วนส่ง boolean ถูกชนิดแต่เป็น false ใช้ business code ของการยอมรับ เช่น acceptTerms=false →1007 และ agreementAccepted/accepted=false →4005

ผลสำเร็จใช้ 200/201/202 ตามรายการ; business failure ใช้ HTTP ตาม error catalog; system failure HTTP 500 code 9000 ไม่ตอบ HTTP 200 ให้ failure ทุกกรณี

ทุก member endpoint อาจตอบ 1010 (401), 1011/9002 (403); ทุก browser mutation อาจตอบ 9008 (403); ทุก endpoint อาจตอบ 9001 (400), 9007 (429) หรือ 9000 (500) ตามบริบท ข้อผิดพลาดก่อนถึงแอป/connection ที่ยกเลิกไม่สามารถรับประกัน JSON body ได้

การเข้าถึง order/product ส่วนตัวของคนอื่นให้ตอบ `OrderNotFound` / `ProductNotFound` เช่นเดียวกับไม่มีข้อมูล ไม่เปิดเผยว่า resource มีอยู่ สิทธิ์ buyer/seller มาจาก current member และ FK จริง ไม่มาจาก query `role`

### Pagination

`GET /me/products` และ `GET /me/orders` รับ `limit` optional integer 1–50 default 20 และ `cursor` optional opaque string ของหน้าก่อน เรียง `created_at DESC, id DESC`; cursor ผูกกับ filter/บทบาทของคำขอ ไม่ใช้ OFFSET ข้ามจนเกิดรายการซ้ำจากการเพิ่มข้อมูลระหว่างหน้า

Response list ใช้ `{ "items": [], "nextCursor": null }`; cursor ใช้ต่อได้กับ filter เดิมเท่านั้น invalid cursor ตอบ 9001

## 3. Endpoint ทั้งหมด

| # | Method / path หลัง `/api/v1` | ผู้เรียก | Parameter / body หลัก | Success data |
|---:|---|---|---|---|
| 1 | GET `/bootstrap` | Public | ไม่มี | BootstrapResponse |
| 2 | POST `/auth/otp/requests` | Public + CSRF | phoneNumber, privacyNoticeVersion | OtpChallengeResponse |
| 3 | POST `/auth/otp/verifications` | Public + CSRF | challengeId, otp | AuthResultResponse |
| 4 | POST `/auth/registration` | OTP continuation + CSRF | registrationToken, displayName, acceptTerms, termsVersion, privacyNoticeVersion | MemberResponse |
| 5 | POST `/auth/logout` | Browser + CSRF | `{}` | `{}` |
| 6 | GET `/me` | Member | ไม่มี | MemberResponse |
| 7 | GET `/me/dashboard` | Member | ไม่มี | DashboardResponse |
| 8 | GET `/me/products` | Member | status?, productType?, limit?, cursor? | ProductListResponse |
| 9 | GET `/deals/{shareToken}` | Public | path shareToken | DealResponse |
| 10 | POST `/products` | Member | `{}` | ProductResponse |
| 11 | GET `/products/{productId}` | เจ้าของสินค้า | path productId | ProductResponse |
| 12 | PUT `/products/{productId}` | เจ้าของสินค้า | expectedRevision + ข้อมูลสินค้า/ราคา | ProductResponse |
| 13 | POST `/products/{productId}/photos` | เจ้าของสินค้า | multipart: file, expectedRevision, caption?, isDefect? | PhotoMutationResponse |
| 14 | PUT `/products/{productId}/photos/{photoId}` | เจ้าของสินค้า | expectedRevision, caption, isDefect | PhotoMutationResponse |
| 15 | PUT `/products/{productId}/photos/order` | เจ้าของสินค้า | expectedRevision, photoIds[] | PhotoMutationResponse |
| 16 | DELETE `/products/{productId}/photos/{photoId}` | เจ้าของสินค้า | query expectedRevision | PhotoMutationResponse |
| 17 | POST `/products/{productId}/publish` | เจ้าของสินค้า | expectedRevision | PublishResponse |
| 18 | POST `/orders` | Buyer | quoteToken, recipient, agreementAccepted | OrderResponse |
| 19 | GET `/me/orders` | Member | role, status?, limit?, cursor? | OrderListResponse |
| 20 | GET `/orders/{orderId}` | Buyer/Seller ของ order | path orderId | OrderResponse |
| 21 | POST `/orders/{orderId}/payments` | Buyer ของ order | method + Idempotency-Key | PaymentActionResponse |
| 22 | GET `/orders/{orderId}/payments/{paymentId}` | Buyer ของ order | path orderId, paymentId | PaymentActionResponse |
| 23 | PUT `/orders/{orderId}/shipment` | Seller ของ order | carrier, trackingNumber | OrderResponse |
| 24 | POST `/orders/{orderId}/confirm-receipt` | Buyer ของ order | accepted: true | OrderResponse |
| 25 | POST `/orders/{orderId}/issue` | Buyer ของ order | description | OrderResponse |
| 26 | POST `/webhooks/stripe` | Stripe + signature | raw Stripe Event | WebhookReceiptResponse |
| 27 | POST `/internal/orders/{orderId}/issue-resolution` | Staff policy | resolution | OrderResponse สำหรับเจ้าหน้าที่ |

## 4. Response DTO ทุกชุด

DTO ในหัวข้อนี้เป็น contract ของ API ไม่ใช่คำสั่งให้รวมข้อมูลกลับเข้า table เดียว ทุก field ระบุไว้ชัด; อ่านผ่าน query/join/projection ได้

### Shared types

| Type | Field ทุกช่อง |
|---|---|
| `PolicyDocument` | `version: string`, `url: string` — URL เอกสาร version นั้น ไม่ใช่ลิงก์ latest ที่เปลี่ยนเนื้อหาใต้ version เดิม |
| `PhotoResponse` | `id: uuid`, `url: string`, `sortOrder: int`, `caption: string?`, `isDefect: bool` — URL สำหรับอ่านภาพ; ไม่เปิด storage credential |
| `PublicSellerResponse` | `displayName: string`, `verificationStatus: string` (`not_started/pending/verified/rejected`) — ไม่เปิดชื่อจริงเพิ่มจากข้อมูลที่ได้รับอนุญาต และไม่เปิดเบอร์/ธนาคาร |
| `AmountResponse` | `currency: "THB"`, `itemPriceMinor: long`, `shippingFeeMinor: long`, `buyerFeeMinor: long`, `sellerFeeMinor: long`, `buyerTotalMinor: long`, `sellerTotalMinor: long` |
| `RecipientResponse` | `name: string`, `phoneE164: string`, `address: string` |
| `ProductSnapshotResponse` | `title: string`, `description: string`, `condition: string`, `hasDefects: bool`, `defectsDescription: string?`, `seller: PublicSellerResponse`, `photos: PhotoResponse[]` — ทุกค่าจาก agreement snapshot รวมไฟล์รูปเดิม |
| `PaymentSummaryResponse` | `id: uuid`, `method: "promptpay/card"`, `status: string`, `amountMinor: long`, `currency: "THB"`, `paidAt: instant?`, `appliedAt: instant?`, `refundedAt: instant?` |
| `IssueResponse` | `description: string`, `openedAt: instant`, `resolution: "release_seller/refund_buyer"?`, `resolvedAt: instant?` |
| `PayoutSummaryResponse` | `status: "pending/processing/succeeded/failed"`, `amountMinor: long`, `currency: "THB"`, `paidAt: instant?` — ไม่ส่ง provider failure_reason ดิบ |
| `OrderListItemResponse` | `id: uuid`, `orderNumber: string`, `viewerRole: "buyer/seller"`, `status: string`, `title: string`, `coverPhotoUrl: string`, `itemPriceMinor: long`, `buyerTotalMinor: long`, `sellerTotalMinor: long`, `currency: "THB"`, `payoutStatus: string?`, `createdAt: instant` — title/รูป/ราคาอ่านจาก agreement |

เครื่องหมาย `/` ในชนิด string หมายถึงค่าที่เลือกได้อย่างใดอย่างหนึ่ง ไม่ใช่ค่า string ที่มี slash จริง

### BootstrapResponse

| Field | Type / รายละเอียด |
|---|---|
| csrfToken | string; ใช้กับ identity/cookie ปัจจุบัน |
| policies | object มี `terms`, `privacy`, `dealTerms` อย่างละ PolicyDocument |
| limits | object: `maxProductPhotos: 6`, `maxPhotoBytes: 10485760`, `maxPhotoPixels: 30000000`, `maxTitleLength: 100`, `maxDescriptionLength: 1500`, `maxDefectsLength: 1000`, `maxCaptionLength: 100`, `maxDisplayNameLength: 40`, `maxRecipientNameLength: 120`, `maxRecipientAddressLength: 700`, `maxTrackingNumberLength: 60`, `maxIssueLength: 1500` |
| pricing | object: `currency: "THB"`, `buyerFeeBasisPoints: 200`, `sellerFeeBasisPoints: 0`, `rounding: "half_up_minor"`, `inspectionHours: 24`; ใช้แสดงประมาณการก่อนรับ quote |
| auth | object: `otpLength: 6`, `otpExpiresInSeconds: 300`, `otpResendAfterSeconds: 30`, `otpMaxAttempts: 5`; server เป็นผู้ enforce |
| paymentMethods | string[] จากวิธีที่ provider/account เปิดใช้อยู่ เช่น `promptpay`, `card`; quote ตรวจตามยอดอีกครั้ง |
| carriers | array ของ `{ code: string, label: string, deliveryTrackingSupported: bool }` เช่น thailand_post, flash, jnt, kex, other; true เฉพาะ integration ที่ทำแล้ว |

ค่าตัวเลขข้างต้นเป็นค่าเริ่มต้นของ contract ซึ่งตั้งจาก config เปลี่ยนค่าที่ส่งให้ UI ได้โดยไม่ฝังตัวเลขซ้ำหลายจุด การแก้ limits ที่กระทบ CHECK ในฐานข้อมูลต้องแก้ migration ให้สอดคล้องด้วย

### Auth DTO

| Type | Field ทุกช่อง |
|---|---|
| `OtpChallengeResponse` | `challengeId: string`, `phoneMasked: string`, `expiresAt: instant`, `resendAvailableAt: instant`, `remainingAttempts: int` |
| `AuthResultResponse` | `nextStep: "ready/complete_profile"`, `member: MemberResponse?`, `registrationToken: string?`, `registrationExpiresAt: instant?` |
| `MemberResponse` | `id: uuid`, `displayName: string`, `phoneE164: string`, `phoneVerifiedAt: instant`, `accountStatus: string`, `sellerStatus: string`, `sellerReadiness: SellerReadinessResponse`, `activeBankAccount: MaskedBankAccountResponse?` |
| `SellerReadinessResponse` | `canAcceptPayment: bool`, `blockingCodes: int[]` — เช่น 2001, 2002; เป็นข้อมูล checklist ภายใน success ไม่ใช่ failure envelope |
| `MaskedBankAccountResponse` | `id: uuid`, `bankCode: string`, `accountLast4: string`, `verificationStatus: string`, `isActive: bool` — เฉพาะเจ้าของบัญชี ไม่ส่ง account_reference |

`nextStep=ready` มี member และตั้ง session cookie; registrationToken/registrationExpiresAt เป็น null ส่วน `complete_profile` มี continuation token อายุสั้นและ member=null ยังไม่ให้สิทธิ์สมาชิกเต็ม

### Product DTO

| Type | Field ทุกช่อง |
|---|---|
| `ProductResponse` | `id: uuid`, `revision: int`, `status: string`, `title: string?`, `description: string?`, `condition: string?`, `hasDefects: bool?`, `defectsDescription: string?`, `itemPriceMinor: long?`, `shippingFeeMinor: long?`, `currency: "THB"`, `inspectionHours: int`, `photos: PhotoResponse[]`, `amounts: AmountResponse?`, `shareUrl: string?`, `seller: PublicSellerResponse`, `createdAt: instant`, `updatedAt: instant` |
| `PhotoMutationResponse` | `productId: uuid`, `revision: int`, `photos: PhotoResponse[]` — ส่งชุดใหม่ทั้งชุดไม่เกิน 6 รูปเพื่อให้ UI sync ลำดับได้ง่าย |
| `PublishResponse` | `productId: uuid`, `revision: int`, `status: "active"`, `shareToken: string`, `shareUrl: string`, `canCheckout: bool`, `checkoutBlockCode: int?` |
| `ProductListResponse` | `items: ProductListItemResponse[]`, `nextCursor: string?` |
| `ProductListItemResponse` | `id: uuid`, `revision: int`, `status: string`, `title: string?`, `coverPhotoUrl: string?`, `itemPriceMinor: long?`, `currency: "THB"`, `shareUrl: string?`, `updatedAt: instant` |
| `DealResponse` | `productId: uuid`, `revision: int`, `status: string`, `product: ProductSnapshotResponse`, `amounts: AmountResponse`, `inspectionHours: int`, `dealTerms: PolicyDocument`, `canCheckout: bool`, `checkoutBlockCode: int?`, `quote: QuoteResponse?` — product เป็นมุมมองรายการขายปัจจุบันจนกว่าจะสร้าง order |
| `QuoteResponse` | `token: string`, `expiresAt: instant`, `availablePaymentMethods: string[]` |

amounts ใน ProductResponse ยังเป็น null หาก draft มีราคา/ค่าส่งไม่ครบ ไม่มีการเรียก provider ตอน preview; ProductSnapshotResponse ใน public deal มีรูปแบบเดียวกับหลักฐาน order แต่คนละช่วงเวลา

### OrderResponse

| Field | Type / รายละเอียด |
|---|---|
| id, orderNumber | uuid, string |
| productId | uuid; สำหรับเชื่อมรายการ ไม่ใช่แหล่งรายละเอียดที่ตกลง |
| viewerRole | buyer / seller / staff; server คำนวณ |
| status | awaiting_payment / awaiting_shipment / shipped / inspection / issue_open / completed / cancelled |
| createdAt, updatedAt | instant |
| reservationExpiresAt | instant?; ใช้ช่วง awaiting_payment |
| buyerConfirmedAt, releaseEligibleAt | instant? แต่ละช่อง |
| agreement | object: `productRevision: int`, `product: ProductSnapshotResponse`, `amounts: AmountResponse`, `inspectionHours: int`, `termsVersion: string`, `termsUrl: string`, `agreedAt: instant` |
| shipment | object: `recipient: RecipientResponse?`, `carrier: string?`, `trackingNumber: string?`, `shippedAt: instant?`, `deliveredAt: instant?` |
| inspectionDeadlineAt | instant?; คำนวณจาก deliveredAt + agreement.inspectionHours |
| payment | PaymentSummaryResponse?; เลือก applied payment ก่อน ถ้ายังไม่มีเลือก attempt ล่าสุด; provider secrets ไม่อยู่ใน DTO นี้ |
| issue | IssueResponse? |
| refundPending | bool; issue ตัดสิน refund_buyer แล้วแต่ยังไม่มี provider-confirmed full refund |
| payout | PayoutSummaryResponse?; สรุป active attempt หรือผลล่าสุด; หากพบหลาย success ให้ reconcile ไม่เอาไปบวกเป็นยอดรับปกติ |
| allowedActions | string[] ที่คำนวณตามตัวตน/สถานะ เช่น pay, resume_payment, submit_shipment, confirm_receipt, report_issue, resolve_issue |

shipment.recipient: ผู้ซื้อเห็นของตนเสมอ; ผู้ขายเห็นเมื่อมี applied payment แล้วและยังมีเหตุใช้งานด้านจัดส่ง/ข้อพิพาท; ก่อนชำระและเมื่อถูกยกเลิกก่อนจัดส่งให้ null; staff ต้องผ่าน policy ที่อนุญาต PII การมี `allowedActions` ไม่ทดแทน authorization ฝั่ง server

`OrderListResponse` = `{ items: OrderListItemResponse[], nextCursor: string? }`

### PaymentActionResponse

| Field | Type / รายละเอียด |
|---|---|
| payment | PaymentSummaryResponse |
| nextAction | object? มี `type: "redirect"`, `url: string`, `expiresAt: instant`; เป็น URL จาก provider adapter ที่ผ่าน allowlist เท่านั้น |
| retryAfterSeconds | int?; ใช้เมื่อ provider outcome ยังไม่ยืนยัน/กำลังเตรียม session |

GET นี้ใช้กลับไปทำ payment เดิมต่อหลัง refresh โดยไม่สร้าง attempt ใหม่; nextAction=null เมื่อไม่มีการกระทำให้ผู้ซื้อทำ เช่นจ่ายสำเร็จ รอผล หรือ session ปิดแล้ว ไม่รับ successUrl/cancelUrl อิสระจาก client; server สร้าง return URL ของ Sure เอง

### DashboardResponse และ WebhookReceiptResponse

| Type | Field ทุกช่อง |
|---|---|
| `DashboardResponse` | `currency: "THB"`, `pendingAmountMinor: long`, `heldForIssueMinor: long`, `payoutProcessingMinor: long`, `pendingOrderCount: int`, `latestOrders: OrderListItemResponse[]` (สูงสุด 5, viewerRole=seller) |
| `WebhookReceiptResponse` | `received: true` |

ยอด dashboard ใช้เฉพาะ order ของผู้ขายที่มี applied payment สำเร็จ ยังไม่คืนเงินเต็มและยังไม่ payout สำเร็จ: issue ที่ยังไม่จบหรือรอคืนเงินเข้า heldForIssue; active payout เข้า payoutProcessing; ที่เหลือเข้า pendingAmount โดยไม่ซ้ำกัน pendingOrderCount นับเฉพาะกลุ่ม pendingAmount ไม่นับ awaiting_payment; ค่ากลุ่มอื่นไม่ถูกรวมเป็นยอดที่ถอนใช้ได้

## 5. รายละเอียด endpoints: สมัคร/เข้าสู่ระบบ/หน้าหลัก

### 01 — GET `/bootstrap`

ไม่มี path/query/body. Public. **200 → BootstrapResponse** และ antiforgery cookie; ใช้ Cache-Control: no-store เพราะมี csrf token ไม่มีการสร้างผู้ใช้ในตาราง users จากการเปิดหน้า

### 02 — POST `/auth/otp/requests`

| Body field | Required / validation |
|---|---|
| phoneNumber | required string; รับมือถือไทย 10 หลักหรือ +66 แล้ว normalize เป็น E.164 ตาม schema |
| privacyNoticeVersion | required string; version ของ notice ที่ UI แสดงจาก bootstrap |

**200 → OtpChallengeResponse**. endpoint เดียวสำหรับส่งครั้งแรก/ส่งอีกครั้ง; server ผูก challenge กับ phone + browser flow, จำกัดทั้งเบอร์/IP/session และทำให้ code เดิมใช้ไม่ได้เมื่อออก code ใหม่ ไม่คืนข้อความว่าเบอร์นี้มีบัญชีแล้วก่อนยืนยัน OTP

เก็บเวลาที่ server รับการแจ้งว่า UI แสดง notice แล้วไปกับ auth flow; นี่ไม่ใช่หลักฐานว่าผู้ใช้อ่านเนื้อหาทั้งหมดจริง การส่ง SMS ล้มเหลวเป็น system error ไม่ตอบ success เพื่อทำเหมือนส่งแล้ว

Errors เฉพาะ: 1005 phone invalid (422), 1008 policy changed (409), 1004 resend too soon (429), 1012 auth rate limit (429)

### 03 — POST `/auth/otp/verifications`

| Body field | Required / validation |
|---|---|
| challengeId | required opaque string จาก endpoint 02 |
| otp | required string เลข 6 หลัก; ห้ามใช้ integer เพราะเลขศูนย์นำหน้าหาย |

**200 → AuthResultResponse**. สมาชิกเดิมตั้ง session cookie; สมาชิกใหม่ออก registrationToken แบบใช้จำกัดสิทธิ์ อายุเริ่มต้น 10 นาทีตาม config ห้าม client กำหนด phoneVerifiedAt / authSubject / sellerStatus

Errors: 1001 invalid code/challenge (422), 1002 expired (410), 1003 attempts exceeded (429), 1011 account unavailable (403). Challenge ถูกใช้แล้วไม่ให้แลกสร้าง session ไม่จำกัดครั้ง; หาก response สูญหายให้ตรวจ `/me` หรือเริ่ม OTP flow ใหม่

### 04 — POST `/auth/registration`

| Body field | Required / validation |
|---|---|
| registrationToken | required; ออกหลัง OTP ผ่าน ผูก auth subject/เบอร์/เวลา server |
| displayName | required string 1–40 ตัวอักษรหลัง trim |
| acceptTerms | required bool ต้องเป็น true |
| termsVersion | required string; version ที่ UI แสดง/ยอมรับจาก bootstrap |
| privacyNoticeVersion | required string; ตรงกับ notice ที่แสดงใน flow และ policy ที่รับได้ |

**201 → MemberResponse**, ตั้ง session cookieและ consume continuation ในขั้นตอนที่กู้คืนได้ ตรวจ unique auth subject/phone เพื่อไม่สร้างสมาชิกซ้ำ หากพบว่าสมาชิกถูกสร้างโดย flow อื่นระหว่างนี้ให้เข้าสู่บัญชีเดิมที่ยืนยันเบอร์เดียวกันได้ แต่ไม่เขียนทับชื่อ/ข้อตกลงเดิมเพราะ request ซ้ำ; ผล reuse ใช้ 200

รับ displayName เท่านั้นในขั้นนี้ ไม่รับเลขบัตร/วันเกิด/บทบาท buyer-seller/หมายเลขบัญชี ทั้ง termsAcceptedAt และ phoneVerifiedAt มาจาก server flow ไม่รับค่าจาก client

Errors: 1006 continuation invalid/expired (401), 1007 terms not accepted (422), 1008 policy version changed (409), 1009 display name invalid (422), 1011 account unavailable (403)

### 05 — POST `/auth/logout`

Body `{}`. **200 → `{}`**. เพิกถอน session ปัจจุบันและล้าง cookie; เรียกซ้ำ/ไม่มี session แล้วก็สำเร็จ ใช้ CSRF protection สำหรับ browser request ไม่ใช่ endpoint ลบบัญชี

### 06 — GET `/me`

ไม่มี parameter/body. Member. **200 → MemberResponse**. รวม readiness + บัญชี active ที่ปกปิดเลข เพื่อใช้ทั้งแท็บโปรไฟล์และบัญชีรับเงิน ไม่แยก API ตามทุกกล่อง UI; ไม่ส่ง verificationReference หรือ authSubject

### 07 — GET `/me/dashboard`

ไม่มี parameter/body. Member. **200 → DashboardResponse**. คำนวณยอดและรายการจาก orders/agreement/payments/payouts/issues ตามนิยามข้างต้น ไม่เพิ่ม balance ลง users และไม่แสดงยอดตัวอย่างคงที่ใน production

### 08 — GET `/me/products`

| Query | Required / validation |
|---|---|
| status | optional; draft / active / reserved / sold / archived; ไม่ส่ง = ทุกสถานะ |
| productType | optional; physical / digital; ไม่ส่ง = ทั้งสองประเภท |
| limit, cursor | optional ตาม pagination |

**200 → ProductListResponse**. ดูได้เฉพาะ seller_id=current member; cursor ผูกกับ status และ productType ที่เลือก; ยังไม่มี product search สาธารณะใน UI นี้

## 6. รายละเอียด endpoints: สินค้า รูป และลิงก์

### 09 — GET `/deals/{shareToken}`

Path `shareToken`: required opaque string ที่ server สุ่มอย่างน้อย 128 bits; ไม่ใช่ running order number. ไม่มี query/body. **200 → DealResponse**; draft/archived/invalid token → 3001 (404)

reserved/sold ยังดูรายละเอียดได้แต่ canCheckout=false, checkoutBlockCode=3002 และ quote=null. ผู้ขายยังไม่ผ่าน verification หรือยังไม่มีบัญชี verified ก็แสดงลิงก์ได้โดยใช้ 2001/2002/2003 เป็น checkoutBlockCode

เมื่อพร้อมซื้อ server ออก **signed quote** อายุเริ่มต้น 5 นาที มี productId/revision, ยอดทุกส่วน, currency, inspectionHours, termsVersion และ expiry อยู่ในข้อมูลที่ตรวจลายเซ็นได้ ไม่รับการแก้ยอดจาก client และไม่เพิ่ม quote table โดยอัตโนมัติ การออก quote ยังไม่จองสินค้า; authorization/availability/verification ต้องตรวจอีกครั้งตอนสร้าง order

ค่าธรรมเนียมคิดเป็น integer: buyerFee = round-half-up(itemPriceMinor × buyerFeeBasisPoints / 10000); buyerTotal = item + shipping + buyerFee; sellerTotal = item + shipping − sellerFee. ค่า pricing ใน quote ถูกตรึงเป็น agreement เมื่อซื้อ ไม่คำนวณค่าธรรมเนียมเก่าจาก config ใหม่ย้อนหลัง

ใช้ no-store เพื่อไม่ cache quote/availability เก่า. Signed token ต้องไม่บรรจุ PII หรือ secret; UI สามารถส่งต่อ token นี้กลับ API ได้แต่ token ไม่ให้สิทธิ์เป็นสมาชิก

### 10 — POST `/products`

Member; body `{}`. **201 → ProductResponse** ที่ status=draft, revision=1, photos=[], ค่าที่ยังไม่กรอก=null. server ตั้ง sellerId จาก session, currency/inspectionHours จาก policy; ไม่รับ sellerId จาก body

สร้าง draft ยังไม่ต้องผ่าน KYC เพื่อให้เริ่มลงสินค้าได้ง่าย ความล้มเหลวในการส่ง response อาจทำให้ client ไม่รู้ว่าสร้างแล้ว ให้ดูรายการ draft ก่อนสร้างใหม่ ไม่อ้างว่า endpoint นี้มี durable generic idempotency registry

### 11 — GET `/products/{productId}`

Path productId UUID. เจ้าของเท่านั้น. **200 → ProductResponse**. ใช้ทั้งแก้ไขและ preview; การกดดูรูป/thumbnail/รายละเอียดเป็นการแสดงผลฝั่ง UI ไม่ต้องมี endpoint นับครั้ง/เปลี่ยนสถานะเพิ่ม. Errors: 3001 (404)

### 12 — PUT `/products/{productId}`

Path productId UUID. Owner. ส่ง **ทุก field ในตาราง**; draft ส่ง null สำหรับข้อมูลยังไม่กรอกได้

| Body field | Type / validation |
|---|---|
| expectedRevision | int > 0 ตรงกับ revision ที่อ่านมา |
| title | string?; ถ้าไม่ null ต้อง 1–100 หลัง trim |
| description | string?; ถ้าไม่ null ต้อง 1–1500 |
| condition | string?; like_new / good / fair |
| hasDefects | bool?; null = ยังไม่ได้เลือก |
| defectsDescription | string? ≤1000; ถ้า hasDefects=false ต้อง null; true ตอน publish ต้องไม่ว่าง |
| defectPhotoIds | uuid[] required; ชุดรูปที่ต้องการทำเครื่องหมายตำหนิ ต้องอยู่ใน product นี้และไม่มีซ้ำ; hasDefects=false/null ต้องเป็น [] |
| itemPriceMinor | long? >0 เมื่อมีค่า; ตรวจ limits ของผลิตภัณฑ์และ safe arithmetic |
| shippingFeeMinor | long? ≥0 เมื่อมีค่า |

**200 → ProductResponse**. ทำได้เฉพาะ draft/active ที่ยังไม่มี order ถือสิทธิ์; active ต้องยังผ่านเงื่อนไข publish หลังแก้. อัปเดต hasDefects, defectsDescription และ isDefect ของรูปตาม defectPhotoIds พร้อม revision ใน transaction เดียวกัน เพื่อให้เปลี่ยนจากไม่มีตำหนิเป็นมีตำหนิได้โดยไม่ติด validation คนละขั้น; active ที่ hasDefects=true ต้องมีอย่างน้อยหนึ่ง ID ส่วน draft อนุญาต [] ระหว่างเตรียมรูป. ถ้าตั้ง hasDefects=false ให้ล้าง isDefect ของรูปทั้งหมด ส่วน caption ยังคงไว้

Errors: 3001/3014 (404 เมื่อไม่พบ product/defect photo ที่อ้าง), 3003 revision mismatch (409), 3005 locked/not editable (409), 3004 incomplete active (422), 3006–3010 field validation (422), 3011/3016 publish photo rules (422); defectPhotoIds มีซ้ำหรือชนิดผิด →9001

### 13 — POST `/products/{productId}/photos`

Owner; multipart อัปโหลดครั้งละหนึ่งไฟล์ UI เลือกหลายรูปได้แล้วส่งตามลำดับ โดยใช้ revision ที่ response ล่าสุดคืนมา

| Form field | Required / validation |
|---|---|
| file | required binary; JPEG/PNG/WebP; ≤10 MiB และ decoded pixels ≤30,000,000; ตรวจ content จริง ไม่เชื่อ MIME/extension อย่างเดียว |
| expectedRevision | required integer >0 |
| caption | optional string ≤100; ว่าง normalize เป็น null |
| isDefect | optional bool default false |

**201 → PhotoMutationResponse**. รวมไม่เกิน 6; server สร้าง photoId และ immutable storage key เอง ต่อท้ายรูป; ถ้า isDefect=true ให้ hasDefects=true ใน transaction เดียวกัน draft ยังเติมคำอธิบายทีหลังได้ แต่ active ต้องมีข้อมูลตำหนิครบก่อนทำให้ active state ไม่ถูกต้อง

หาก storage สำเร็จแต่ DB transaction ล้มเหลว ต้องเก็บงาน cleanup orphan ที่ไม่มี snapshot อ้างถึง อย่าส่ง success จน DB commit และอย่าเขียนทับไฟล์เก่า. Errors: 3001/3003/3005, 3009 active defect description incomplete (422), 3012 too many (422), 3013 invalid image (422), 3017 caption invalid (422), 9005 too large (413). ถ้าจะเพิ่มตำหนิครั้งแรกให้ active product ให้อัปโหลดรูปแบบ isDefect=false ก่อน แล้วส่งคำอธิบายกับ defectPhotoIds ผ่าน endpoint 12 พร้อมกัน

### 14 — PUT `/products/{productId}/photos/{photoId}`

Path IDs UUID. Body `expectedRevision: int`, `caption: string?` ≤100, `isDefect: bool` ทั้งสาม required. **200 → PhotoMutationResponse**

ตรวจ photo อยู่ใน product ของผู้เรียก; เพิ่ม revision เมื่อแก้ caption/flag. การตั้ง defect flag ทำ hasDefects=true ได้ แต่ต้องไม่ทำ active product ผิดกฎ; การยกเลิก flag ไม่เปลี่ยน hasDefects=false อัตโนมัติหากผู้ขายยังแจ้งตำหนิไว้

Errors: 3001/3014 (404), 3003/3005 (409), 3009 (422) เมื่อ active ยังไม่มีคำอธิบายตำหนิ, 3017 (422), 3016 (422) เมื่อ active จะไม่เหลือรูปตำหนิตามเงื่อนไข; ใช้ endpoint 12 เมื่อจำเป็นต้องเปลี่ยนคำอธิบายกับ defect flags พร้อมกัน

### 15 — PUT `/products/{productId}/photos/order`

Body `expectedRevision: int`, `photoIds: uuid[]` required. ต้องเป็น photoId ทุกตัวของรายการปัจจุบันครบหนึ่งครั้งไม่มีซ้ำ/ต่างรายการ; จำนวนเท่าเดิม 0–6 (active ต้อง ≥1). **200 → PhotoMutationResponse**

ตัวแรกเป็นรูปปก และ server ตั้ง sortOrder=0..n−1. ใช้ transaction + deferred unique constraint ตาม DDL เมื่อสลับลำดับ; ไม่สร้าง photoId ใหม่ และไม่เพิ่ม cover_image_id ซ้ำ. Errors: 3001/3003/3005 และ 3015 invalid permutation (422)

### 16 — DELETE `/products/{productId}/photos/{photoId}`

Path IDs UUID; query `expectedRevision` required integer >0; ไม่มี body. **200 → PhotoMutationResponse** (ไม่ใช้ 204)

ลบความสัมพันธ์รูปปัจจุบันและจัด sortOrder ใหม่พร้อม revision; active ห้ามเหลือรูปศูนย์หรือไม่มีรูปตำหนิเมื่อแจ้งว่ามีตำหนิ. เก็บ immutable object ถ้ามี agreement snapshot อ้างถึง. Errors: 3001/3014 (404), 3003/3005 (409), 3011/3016 (422)

### 17 — POST `/products/{productId}/publish`

Owner; body `expectedRevision: int` required. **200 → PublishResponse**. ตรวจ title/description/condition/defect choice/price/shipping และรูป 1–6; มีตำหนิต้องมีทั้งคำอธิบายและ defect photo

ออก shareToken ครั้งเดียวและเปลี่ยน draft→active; publish ไม่เปลี่ยนรายละเอียดสินค้า จึงไม่เพิ่ม content revision เพียงเพราะเรียกซ้ำ หาก active อยู่แล้วและ revision ตรงให้คืนลิงก์เดิม ไม่สร้าง token ใหม่ทุกครั้ง

คง flow “สร้างลิงก์ก่อนได้ แต่ยังชำระไม่ได้จน verified” ตาม UI. Errors: 3001/3003/3005 และ 3004/3009/3011/3016 ตามข้อมูลไม่ครบ

## 7. รายละเอียด endpoints: สั่งซื้อ ชำระ จัดส่ง ตรวจรับ

### 18 — POST `/orders`

Buyer ต้อง sign in แล้ว. ไม่รับ buyerId/sellerId หรือราคาจาก client

| Body field | Required / validation |
|---|---|
| quoteToken | required string จาก public deal; ตรวจ signature/expiry/product revision และ policy ที่รับได้ |
| recipient | required object ตามสาม field ด้านล่าง |
| recipient.name | required string 1–120 หลัง trim |
| recipient.phoneNumber | required string มือถือไทย 10 หลักหรือ +66; normalize เป็น phoneE164 |
| recipient.address | required string 10–700 หลัง trim; ที่อยู่แบบช่องข้อความเดียวตาม UI |
| agreementAccepted | required bool ต้อง true; ยืนยันสินค้า/ตำหนิ/ยอด/เงื่อนไขใน quote |

**201 → OrderResponse**. ลำดับ transaction: lock product → ตรวจไม่มี order ที่ถือสิทธิ์ + ไม่ใช่ซื้อของตนเอง + seller/bank readiness → ตรวจ quote → สร้าง orders + order_agreements + order_shipments → product เป็น reserved → commit

status เริ่ม awaiting_payment; reservationExpiresAt มาจาก server configuration ที่สอดคล้องอายุ payment session ของ adapter; ไม่ถือว่า quote TTL = เวลาจอง. ตรึง product snapshot และ immutable photo keys ก่อนส่งคำขอ payment ไป provider

**การส่งซ้ำโดยไม่เพิ่ม idempotency table:** ถ้ามี order ที่ยังไม่ cancelled ของ buyer คนเดิมใน product นี้และข้อมูล agreement จาก quote + recipient ที่ normalize แล้วตรงกัน ให้คืน order เดิม **200** รวมกรณีที่สถานะเดินหน้าแล้ว ไม่สร้าง agreement/payment ซ้ำ. ตรวจลายเซ็น token ก่อน; retry ของ order เดิมที่สร้างทันเวลาอนุญาตได้แม้ token หมดอายุภายหลัง แต่ token หมดอายุใช้สร้าง order ใหม่ไม่ได้. ถ้าข้อมูลต่างกันคืน 4011 ไม่แก้ agreement เดิม. กรณีคนอื่นถือสิทธิ์อยู่คืน 3002. History ที่ cancelled ไม่ถูก reuse เป็น checkout ใหม่: ถ้า product กลับ active อย่างถูกต้องและ payment เก่าปิด/reconcile แล้ว buyer ใช้ fresh valid quote สร้าง order ใหม่ได้

Errors: 3001 (404), 3002/3003 (409), 2001–2003 (409), 4002 self purchase (422), 4003 invalid quote (422), 4004 expired quote (409), 4005 no agreement (422), 4008–4010 recipient validation (422), 4011 existing order differs (409), 1008 terms version no longer accepted (409)

### 19 — GET `/me/orders`

| Query | Required / validation |
|---|---|
| role | required buyer / seller; เป็น filter ของความสัมพันธ์จริง ไม่ใช่สิทธิ์ที่ผู้ใช้ตั้งเอง |
| status | optional status ตาม orders; ไม่ส่ง = ทุกสถานะ |
| limit, cursor | optional ตาม pagination |

**200 → OrderListResponse**. Buyer filter ตาม buyer_id; seller filter join products.seller_id; ไม่มี query userId ให้ดูคนอื่น. Empty list ใช้ items=[] ไม่ใช่404

### 20 — GET `/orders/{orderId}`

Path orderId UUID. Buyer/Seller ของ order. ไม่มี query/body. **200 → OrderResponse**; ไม่เกี่ยวข้อง/ไม่มี → 4001 (404)

ใช้โหลดหน้า detail, timeline, countdown, สถานะ payment/payout และแสดงรายละเอียดสินค้าที่ตกลงจาก agreement; poll แบบมี backoff เฉพาะขณะรอผล ไม่ต้องมี status endpoint ต่อทุก table

### 21 — POST `/orders/{orderId}/payments`

Path orderId UUID. Buyer ของ orderเท่านั้น. Header `Idempotency-Key` required UUID string; body มี `method: "promptpay" | "card"` required เพียงช่องเดียว

**201 → PaymentActionResponse** เมื่อสร้าง attempt พร้อม nextAction, **202 → PaymentActionResponse** เมื่อบันทึก pending แล้วรอเตรียม session/ตรวจผล, **200 → PaymentActionResponse** เมื่อใช้ attempt เดิมจาก key เดิม

ขั้นตอนและข้อกำหนด:

1. Lock order ตรวจ awaiting_payment, reservation ยังไม่หมด, ไม่มี applied payment, seller/bank ยังพร้อม และ method รองรับยอดนี้
2. ใส่ payments row กับ amount/currency จาก agreement และ idempotency key ก่อนเรียก provider. Request ที่ key เดิมต้องตรวจ order+member+method ตรงกับเดิม ถ้าต่างตอบ 5005
3. ถ้ามี pending attempt คนละ key แล้วตอบ 5004 ไม่สร้างอันใหม่ ให้ผู้ซื้อกลับไปดู attempt เดิมจาก OrderResponse และ endpoint 22
4. เรียก gateway นอก DB transaction ที่ถือ lock ยาว แล้วบันทึก provider reference ด้วยการตรวจสถานะอีกครั้ง; กรณี Stripe Checkout สเปกนี้เก็บ Checkout Session ID เป็น provider_payment_id และอ่าน PaymentIntent/Refund ผ่าน session + metadata ที่ server ตั้ง ไม่ตีความ field นี้ว่าต้องเป็น pi_ เสมอ
5. ค่า provider idempotency key สร้างแบบคงที่จาก paymentId/operation และเก็บ/สร้างซ้ำแบบเดิมได้ ห้ามส่ง operation เดิมด้วย key ใหม่เพราะ timeout
6. Provider timeout ที่ยังไม่ทราบผลต้องคง pending, ให้ boundary log + wrap เป็น system failure ตาม AGENTS เมื่อมี exception; retry ด้วย key เดิมจะอ่าน pending แล้วคืน 202/ของเดิมได้. Worker ตรวจผลและกู้ provider reference ต่อ ไม่สั่งครั้งใหม่หลัง provider ลืม key จนกว่าจะ reconcile
7. Payment page ต้องหมดอายุภายใน reservation window ที่ยืนยันกับ adapter; ถ้า window ที่เหลือสั้นเกินสร้าง session ให้กลับไป refresh/reconcile order ไม่สร้าง session ยาวกว่าการจองหรือปล่อยสินค้าทั้งที่ session เก่ายังจ่ายได้
8. URL กลับ Sure ใช้เพื่อแสดงผลแล้ว GET order เท่านั้น ไม่เปลี่ยนสถานะ paid จาก query string/client callback

Errors: 4001 (404), 9002 wrong role (403), 4006 invalid order state (409), 4007 reservation expired (409), 2001–2003 (409), 5002 unsupported method (422), 5003 paid already (409), 5004 pending exists (409), 5005 key conflict (409), 5006 previous outcome unconfirmed (409), 5007 amount unsupported by method (422), 9011 missing/invalid idempotency key (400)

หาก key เดิมอ้าง attempt ที่สำเร็จไปแล้ว ให้คืนผลนั้น 200 ก่อนใช้ข้อผิดพลาด paid already; 5003 ใช้กับคำขอ attempt ใหม่หลังมี applied payment

### 22 — GET `/orders/{orderId}/payments/{paymentId}`

Path IDs UUID ต้องสัมพันธ์กัน. Buyer เท่านั้น. **200 → PaymentActionResponse**; คืน redirect เดิมได้เมื่อ session ยังเปิดและ order ยังชำระได้; เมื่อ processing ให้ nextAction=null และ retryAfterSeconds; เมื่อจ่าย/หมดอายุแล้วไม่คืน URL ที่ชวนให้ชำระซ้ำ

ไม่ให้ GET นี้สร้าง payment attempt หรือยืนยันจ่ายจากค่าที่ browser ส่ง Provider reconciliation ทำใน service/worker ที่ตรวจผลจริงเท่านั้น. Errors: 4001/5001 (404), 9002 (403). Cache-Control: no-store ทั้ง endpoint 21/22

### 23 — PUT `/orders/{orderId}/shipment`

Seller ของ order. Body:

| Field | Required / validation |
|---|---|
| carrier | required string จาก bootstrap.carriers[].code |
| trackingNumber | required string 5–60 หลัง trim; adapter อาจตรวจรูปแบบเฉพาะขนส่งเพิ่ม |

**200 → OrderResponse**. ต้องมี applied payment ที่ succeeded และ status=awaiting_shipment; server ตั้ง shippedAt และ status=shipped ใน transaction เดียวกัน ไม่รับ deliveredAt หรือ shippedAt จากผู้ขาย

เรียกซ้ำด้วย carrier+tracking เดิมคืนข้อมูลปัจจุบัน 200 ไม่เลื่อน shippedAt; ถ้าต่างกันหลังส่งแล้วคืน 6003 รุ่นนี้ไม่มี UI แก้เลขพัสดุหลังยืนยัน จึงไม่เปิดเขียนทับประวัติโดยไม่ตั้งใจ. `other` หรือ adapter ที่ยังติดตามไม่ได้ต้องตรวจผลผ่านงานเจ้าหน้าที่ที่มีหลักฐาน ไม่เริ่มจับเวลา 24 ชั่วโมงเอง

Errors: 4001 (404), 9002 (403), 4006 (409), 6001 carrier invalid (422), 6002 tracking invalid (422), 6003 different shipment already exists (409)

### 24 — POST `/orders/{orderId}/confirm-receipt`

Buyer. Body `accepted: true` required ยืนยันผลตรวจรับ. **200 → OrderResponse**

Lock order เดียวกับ issue/inspection worker: ต้องเป็น inspection มี trusted deliveredAt, ไม่มี issue และยังอยู่ในเงื่อนไขตรวจรับ. ตั้ง buyerConfirmedAt/releaseEligibleAt ด้วย server clock และ status=completed; **ยังไม่ตั้ง payout.succeeded**. Worker เป็นผู้เริ่มจ่ายจริง

ถ้ายืนยันสำเร็จไปแล้วให้คืน order เดิม 200 ไม่สร้าง payout ซ้ำ. ถ้าเวลาเลย deadline และ worker ปิดการตรวจรับแล้ว/กำลังปิด ให้สะท้อนสถานะปัจจุบัน ไม่ย้อนเวลา buyerConfirmedAt ให้ดูเหมือนกดยืนยันก่อนหมดเวลา

Errors: 4001 (404), 9002 (403), 4005 accepted=false (422), 4006 (409), 7001 inspection not started (409), 7002 deadline ended (409), 7008 issue blocks release (409); accepted missing/null/type ผิด →9001

### 25 — POST `/orders/{orderId}/issue`

Buyer. Body `description: string` required 1–1500 หลัง trim. **201 → OrderResponse**. Transaction เดียวกับ state change: ต้องอยู่ inspection, serverNow < inspectionDeadlineAt, ยังไม่ confirm/release และยังไม่ส่ง payout; สร้าง order_issues และเปลี่ยน order เป็น issue_open

การส่งซ้ำเมื่อมี issue เปิดอยู่และข้อความ normalize ตรงกันคืน 200; หากข้อความต่างคืน 7003 ไม่แก้หลักฐานเดิมเงียบ ๆ. นับขอบเขตเวลาชัดเจน: เท่ากับ deadline ถือว่าหมดช่วง; การรอ request ใน network ไม่ใช้ client timestamp ย้อนสิทธิ์

Errors: 4001 (404), 9002 (403), 4006 (409), 7001 (409), 7002 (409), 7003 different issue already open (409), 7004 description invalid (422), 7006 issue already resolved (409)

## 8. API ฝั่งผู้ให้บริการและเจ้าหน้าที่

### 26 — POST `/webhooks/stripe`

เป็น Controller เช่นเดียวกัน. ไม่ใช้ browser session/CSRF แต่ต้องตรวจ `Stripe-Signature` กับ raw body ก่อน deserialize/process; เลือกและ pin Stripe API/event version ที่ integration ใช้ รุ่นเริ่มต้นนี้รับ **snapshot Event** เพื่อกำหนด body ที่อ่านให้ชัด ไม่รับ arbitrary JSON ให้ client มา mark-paid

**Provider body** เป็น Stripe Event ตามเวอร์ชันที่ pin ไม่ใช่ DTO ที่ลูกค้าของเราออกแบบเอง Field ที่ adapter ต้องอ่าน:

| Field | Type / ใช้ทำอะไร |
|---|---|
| id | string event id; ใช้ audit/correlation; ไม่เชื่อเพียง event id เพื่อข้ามการตรวจ state |
| type | string; เลือก handler ตามชนิด event |
| api_version | string/null ตาม event; ตรวจเข้ากับ adapter ที่ pin |
| livemode | bool; ต้องตรง environment |
| created | integer Unix seconds; event time ไม่ใช้แทน deliveredAt หรือ server processing time |
| data.object | Stripe object เช่น Checkout Session หรือ Refund; ตรวจประเภทและดึงสถานะจาก provider เมื่อจำเป็น |
| data.object.id | string provider object id |
| data.object.metadata | object optional; server ตั้ง internal paymentId/orderId ไว้เพื่อ reconcile ไม่ใช้ metadata เพียงอย่างเดียวเป็นหลักฐานว่าเงินเข้า |

Stripe อาจมี field เพิ่มตามเวอร์ชัน จึงไม่ใช้กฎ reject unknown-fields ของ public DTO กับ provider payload เก็บ raw bytes ไว้เฉพาะขณะตรวจ signature; ห้าม log raw payload ทั้งก้อน

รายการ event ที่ adapter รุ่นนี้ต้องจัดการ:

| Event | วิธีเปลี่ยนข้อมูล |
|---|---|
| checkout.session.completed | ตรวจ session/payment_status และยอด/THB; completed อย่างเดียวไม่เพียงพอที่จะถือว่ารับเงินแล้ว |
| checkout.session.async_payment_succeeded | ดึงผลปัจจุบันและใช้กฎ apply receipt เดียวกัน |
| checkout.session.async_payment_failed | ตรวจว่า session/attempt สิ้นสุดและไม่มีเงินสำเร็จแล้วจึงเปลี่ยน attempt; ห้าม event เก่าเขียนทับ succeeded/refunded |
| checkout.session.expired | ตรวจยืนยันกับ provider ก่อนปิด attempt; ไม่ถือว่าการ expire session ยกเลิกเงินจริงที่เกิดไปแล้ว |
| refund.created / refund.updated / refund.failed | ตรวจ Refund object และยอดรวม refund ที่ succeeded; ตั้ง refundedAt/status=refunded เมื่อคืนเต็มจำนวนสำเร็จจริงเท่านั้น |

Refund events รวมถึงผลที่เกิดใน provider dashboard ต้อง reconcile กับ payment เดิม ห้ามอาศัยเพียงคำตัดสินของเจ้าหน้าที่หรือสถานะ charge.refunded event โดยไม่ตรวจ refund สำเร็จ [3–5]

**200 → `{ "received": true }`** ภายใน success envelope เมื่อทำ update ที่จำเป็น commit แล้ว หรือ durably enqueue งานได้; duplicate/irrelevant signed event ที่จัดการได้คืน 200 ไม่ให้ provider retry สิ่งที่จบแล้ว. ถ้ายังไม่มี durable queue ให้ process ส่วน transaction สั้น ๆ ให้เสร็จก่อน ACK; ห้าม fire-and-forget ใน memory แล้วตอบสำเร็จ

Invalid signature → 9009 (400); malformed/ผิด environment/invalid event ที่ประมวลผลไม่ได้ → 9010 (400); infrastructure failure → log + wrap → 9000 (500) เพื่อให้ provider retry. ไม่ส่ง business failure ปกติ เช่น product sold ไปให้ webhook retry ไม่จบ ให้บันทึกเงินจริงที่เกิดและแยก reconcile

**Apply payment:** lock order; ตรวจ provider account, provider reference, amount/currency และสถานะปัจจุบัน; บันทึกเงินจริง paidAt แล้วตั้ง appliedAt เพียงหนึ่ง receipt ที่ใช้ได้ เมื่อสำเร็จจึง order awaiting_shipment และ product sold. หาก order ยกเลิกแล้วหรือ receipt ซ้ำ/ยอด THB ผิด ให้บันทึก paidAt แต่ไม่ apply/fulfill/payout; ส่ง operational reconciliation โดยใช้รายการ un-applied receipt เป็นหลักฐาน. Snapshot ไม่ถูกสร้างใหม่จาก webhook

หากเป็นเงินจริงสกุลอื่นหรือข้อเท็จจริงที่ CHECK ของ schema นี้เก็บไม่ได้ ต้องเก็บใน durable quarantine ของ integration/operations ที่รักษา provider reference/ยอด/สกุลเงินจริงก่อน ACK; ถ้ายังเก็บอย่างปลอดภัยไม่ได้ให้ล้มเหลวและ retry ห้ามบิด currency เป็น THB หรือ ACK หลังเขียนเพียง log. Partial refund หรือ money change นอก UI ต้องสร้าง durable hold/reconcile และ worker ต้องตรวจ hold/ผล provider ก่อน payout ไม่ถือว่า payment.status=succeeded อนุญาตให้จ่ายเต็มได้เสมอ

### 27 — POST `/internal/orders/{orderId}/issue-resolution`

สำหรับเจ้าหน้าที่ที่ผ่าน server-side authorization policy `ResolveOrderIssues` เท่านั้น ไม่รับ role=staff จาก request และไม่ตีความ seller_status ว่าเป็นสิทธิ์เจ้าหน้าที่ ไม่มีปุ่มนี้ใน UI ลูกค้าปัจจุบัน

Path orderId UUID. Body `resolution: "release_seller" | "refund_buyer"` required. **200 → OrderResponse** (viewerRole=staff)

- Lock order + issue; ต้องมี issue เปิดและยังไม่มี payout สำเร็จ/กำลังส่งที่ผลไม่ชัด ก่อนบันทึก outcome. เก็บผู้ตัดสิน/correlation/resource/ผลใน audit infrastructure ที่ควบคุมสิทธิ์โดยไม่แอบเพิ่มคอลัมน์ใน users/order_issues
- release_seller: ตั้ง issue.resolution/resolvedAt พร้อม releaseEligibleAt และ completed; worker จ่ายภายหลัง
- refund_buyer: ตั้ง issue.resolution/resolvedAt; order ยัง issue_open ระหว่าง refundPending=true; worker ส่ง full refund ด้วย key คงที่และดึงผลยืนยัน; เมื่อสำเร็จ payment.refunded และ order.cancelled. Product ที่เคยส่งแล้วคง sold จนมี flow ตัดสินเรื่องคืนสินค้าที่ออกแบบจริง ไม่เปิดขายซ้ำอัตโนมัติ
- เรียกซ้ำด้วยผลเดิมคืน 200; ต่างจากผลที่ตัดสินแล้วคืน 7006 ไม่เขียนทับ resolution

Errors: 4001 (404), 9002 (403), 7005 no issue (404), 7006 already resolved differently (409), 7007 invalid resolution (422), 5010 refund not allowed (409), 8002/8003/8004 เมื่อการจ่ายผู้ขายทำให้ผลขัดกัน (409)

## 9. Background jobs ที่ต้องมีแต่ไม่เพิ่ม public endpoints

| งาน | อ่าน / เขียน | กฎและเหตุผล |
|---|---|---|
| Reservation expiry | orders, products, payments | ครบเวลาต้องตรวจ/expire/cancel payment session กับ provider และยืนยันว่าไม่มีผลชำระค้างก่อน cancel order/ปล่อยสินค้า; ถ้าผลไม่ชัดยังคงจองและ reconcile |
| Pending payment recovery | payments, orders | กู้ external session หลัง timeout/crash ด้วย key/ref เดิม; ตรวจ event ที่ขาดและ receipt ที่ยังไม่ apply |
| Shipment status sync | order_shipments, orders | ดึงผลจาก carrier adapter ที่ตรวจสอบได้ ตั้ง deliveredAt ครั้งแรกและ inspection; event ซ้ำไม่เลื่อน deadline |
| Inspection expiry | orders, order_issues, agreements, shipments | เมื่อ now ≥ deadline และไม่มี issue/ยืนยันไปแล้ว ให้ releaseEligibleAt + completed ภายใต้ lock เดียวกับ confirm/report |
| Payout execution/reconciliation | payouts, seller_bank_accounts, orders, payments, issues | ตรวจ eligibility, applied payment ไม่คืนเงิน, ไม่พบ hold/unknown/สำเร็จเดิม; insert pending ก่อนเรียก bank/provider; external result เป็นผู้ยืนยัน succeeded |
| Full refund execution/reconciliation | issues, payments, orders | refund_buyer เป็นคำสั่งที่อ่านกลับได้; ใช้ deterministic key เช่น operation+paymentId; ตรวจ refund object/reference จาก provider ก่อน retry ห้ามทำให้ timeout กลายเป็น refund success |

Worker ต้องมีวิธี claim งาน/lock และ recovery ที่ durable ไม่ใช้ in-memory timer เป็นหลักฐานว่าทำครบ เงินที่ PSP settle เข้าบริษัทเป็นอีก workflow หนึ่งนอก seller payout และยังไม่มี UI/report สำหรับ settlement/บัญชีแยกประเภทในรุ่นนี้

**ข้อจำกัดที่ต้องแก้ให้ตรงเมื่อต่อเงินจริง:** schema 10 ตารางนี้ครอบคลุม business state ตาม UI แต่ไม่ได้มี webhook inbox, generic idempotency registry, audit trail ของเจ้าหน้าที่, refund attempt detail หรือ provider dispute ledger ในตัว หากจะ ACK ก่อน process/ทำ audit ระดับรายการ/รองรับ chargeback ต้องมี durable infrastructure หรือปรับแบบที่เจาะจงก่อนอ้างว่าครอบคลุมแล้ว ไม่มี public client flag ใช้ข้ามข้อจำกัดนี้

กรณีผล provider ไม่ชัดหรือ callback มาผิดลำดับ อย่าปล่อย worker จ่ายเพราะมีเพียงเวลาใน orders; payout ที่ timeout ต้องคง pending/processing หรือ hold ที่ตรวจสอบได้ ไม่เปลี่ยนเป็น failed เพื่อเปิดทาง retry key ใหม่; ถ้า gateway ไม่รองรับ idempotency/reconciliation ที่พิสูจน์ได้ ให้หยุด attempt นั้นเพื่อแก้ผล ไม่ retry โอนเงินจริงอัตโนมัติ

## 10. สถานะและแหล่งข้อมูลที่ใช้จริง

| เหตุการณ์ | ผู้ยืนยัน | Transaction / ผล |
|---|---|---|
| สร้างลิงก์ | Seller + validator | draft → active; readiness ยังบล็อกซื้อได้ |
| เริ่มซื้อ | Buyer + server quote | active → reserved; สร้าง order/agreement/shipment พร้อมกัน |
| จ่ายสำเร็จ | Provider verified receipt | payments.paidAt/appliedAt → awaiting_shipment; product sold |
| แจ้งพัสดุ | Seller ของ order | shippedAt + tracking → shipped |
| ส่งถึง | Trusted carrier/verified staff process | deliveredAt → inspection; คำนวณ deadline |
| แจ้งปัญหา | Buyer ก่อน deadline | issue_open; หยุดการเริ่ม payout |
| ยืนยัน/หมดเวลาโดยไม่มีปัญหา | Buyer / worker | completed + releaseEligibleAt; ยังไม่แปลว่าเงินถึงผู้ขาย |
| โอนผู้ขายสำเร็จ | Payout provider verified result | payouts.succeeded + paidAt |
| ตัดสินคืนผู้ซื้อ | Authorized staff | resolution=refund_buyer; รอผลคืนจริง |
| คืนเต็มสำเร็จ | Payment provider verified result | payment.refunded + refundedAt; order.cancelled ตาม flow คืนเงิน |

ทุก mutation ของรายการที่เกี่ยวกันต้องมีลำดับ lock ที่แน่นอน ใช้ product ก่อน order หากต้อง lock ทั้งคู่ เพื่อเลี่ยง worker/checkout จับ lock สวนทางกัน และใช้ partial unique constraints จาก schema เป็นแนวป้องกันสุดท้าย

## 11. ตัวอย่าง JSON สำคัญ

ตัวอย่างค่าทั้งหมดเป็นข้อมูลสาธิต ไม่ใช่ endpoint ที่เรียกได้จริง

### ส่ง OTP

Request ของ endpoint 02:

```json
{
  "phoneNumber": "0812345678",
  "privacyNoticeVersion": "privacy-v1"
}
```

HTTP 200:

```json
{
  "success": true,
  "data": {
    "challengeId": "opaque-challenge-example",
    "phoneMasked": "081****678",
    "expiresAt": "2026-12-01T08:05:00Z",
    "resendAvailableAt": "2026-12-01T08:00:30Z",
    "remainingAttempts": 5
  }
}
```

OTP ผิด HTTP 422:

```json
{ "success": false, "code": 1001 }
```

### บันทึกสินค้า

Request ของ endpoint 12:

```json
{
  "expectedRevision": 4,
  "title": "iPhone 13 128 GB",
  "description": "เครื่องและสายชาร์จ ใช้งานได้ตามปกติ",
  "condition": "good",
  "hasDefects": true,
  "defectsDescription": "รอยขีดที่มุมขวาล่างตามรูป",
  "defectPhotoIds": ["0d8e3ac5-dd56-460d-ae84-2884f9212147"],
  "itemPriceMinor": 1500000,
  "shippingFeeMinor": 10000
}
```

ตัวอย่างยอดที่ server คำนวณใน AmountResponse:

```json
{
  "currency": "THB",
  "itemPriceMinor": 1500000,
  "shippingFeeMinor": 10000,
  "buyerFeeMinor": 30000,
  "sellerFeeMinor": 0,
  "buyerTotalMinor": 1540000,
  "sellerTotalMinor": 1510000
}
```

### สร้าง order

Request ของ endpoint 18:

```json
{
  "quoteToken": "signed-quote-example",
  "recipient": {
    "name": "ผู้รับตัวอย่าง",
    "phoneNumber": "0812345678",
    "address": "99 ถนนตัวอย่าง แขวงตัวอย่าง เขตตัวอย่าง กรุงเทพฯ 10110"
  },
  "agreementAccepted": true
}
```

Response คืน OrderResponse เต็มตามหัวข้อ 4 ไม่ย่อทิ้ง field ใน implementation ตัวอย่างต่อไปนี้เป็น response endpoint 20 ในช่วงรอตรวจรับ:

```json
{
  "success": true,
  "data": {
    "id": "7b20a646-015e-43cf-9120-034e65008a28",
    "orderNumber": "SR-00129",
    "productId": "df235817-ad6b-4216-a347-9d427dd69031",
    "viewerRole": "buyer",
    "status": "inspection",
    "createdAt": "2026-12-01T08:00:00Z",
    "updatedAt": "2026-12-02T08:00:00Z",
    "reservationExpiresAt": "2026-12-01T09:00:00Z",
    "buyerConfirmedAt": null,
    "releaseEligibleAt": null,
    "agreement": {
      "productRevision": 5,
      "product": {
        "title": "iPhone 13 128 GB",
        "description": "เครื่องและสายชาร์จ ใช้งานได้ตามปกติ",
        "condition": "good",
        "hasDefects": true,
        "defectsDescription": "รอยขีดที่มุมขวาล่างตามรูป",
        "seller": { "displayName": "ผู้ขายตัวอย่าง", "verificationStatus": "verified" },
        "photos": [
          {
            "id": "0d8e3ac5-dd56-460d-ae84-2884f9212147",
            "url": "https://images.sure.example/immutable/photo-example.jpg",
            "sortOrder": 0,
            "caption": "ภาพเครื่องและรอยที่มุม",
            "isDefect": true
          }
        ]
      },
      "amounts": {
        "currency": "THB",
        "itemPriceMinor": 1500000,
        "shippingFeeMinor": 10000,
        "buyerFeeMinor": 30000,
        "sellerFeeMinor": 0,
        "buyerTotalMinor": 1540000,
        "sellerTotalMinor": 1510000
      },
      "inspectionHours": 24,
      "termsVersion": "deal-terms-v1",
      "termsUrl": "https://sure.example/policies/deal-terms-v1",
      "agreedAt": "2026-12-01T08:00:00Z"
    },
    "shipment": {
      "recipient": {
        "name": "ผู้รับตัวอย่าง",
        "phoneE164": "+66812345678",
        "address": "99 ถนนตัวอย่าง แขวงตัวอย่าง เขตตัวอย่าง กรุงเทพฯ 10110"
      },
      "carrier": "thailand_post",
      "trackingNumber": "EXAMPLE12345TH",
      "shippedAt": "2026-12-01T10:00:00Z",
      "deliveredAt": "2026-12-02T08:00:00Z"
    },
    "inspectionDeadlineAt": "2026-12-03T08:00:00Z",
    "payment": {
      "id": "1e58321a-6f1f-4669-9842-f84eea623ff2",
      "method": "promptpay",
      "status": "succeeded",
      "amountMinor": 1540000,
      "currency": "THB",
      "paidAt": "2026-12-01T08:02:00Z",
      "appliedAt": "2026-12-01T08:02:01Z",
      "refundedAt": null
    },
    "issue": null,
    "refundPending": false,
    "payout": null,
    "allowedActions": ["confirm_receipt", "report_issue"]
  }
}
```

### System error

HTTP 500 หลัง catch/log/wrap และ global handler:

```json
{ "success": false, "code": 9000 }
```

รายละเอียด exception อยู่ใน log ที่ควบคุมสิทธิ์ ใช้ X-Correlation-Id ตามเรื่อง โดยไม่มี SQL/provider exception message ใน JSON

## 12. Mapping API กลับ 10 ตาราง

| ตาราง | API / งานที่ใช้ |
|---|---|
| users | registration, /me, ownership; OTP/session อยู่ auth infrastructure |
| seller_bank_accounts | /me masked account/readiness; checkout eligibility; payout worker; ยังไม่เปิด public CRUD จาก stub |
| products | draft/read/update/publish/public deal/own list; reservation/sold workflow |
| product_photos | upload/update/reorder/delete; snapshot อ่าน immutable object |
| orders | create/list/detail/confirm; workflow state และเวลาหลัก |
| order_agreements | create order ครั้งเดียว; detail อ่าน snapshot/ยอด/เงื่อนไข; ไม่มี update agreement endpoint |
| order_shipments | recipient ตอน create order; seller tracking; trusted delivery sync |
| order_issues | buyer report; staff resolution; payout hold |
| payments | start/resume payment; webhook/reconcile/refund; applied receipt |
| payouts | worker สั่ง/ตรวจผล; order/dashboard อ่านผล; ไม่มี client mark-paid/withdraw endpoint |

**ไม่มี endpoint เพิ่มเพียงเพราะกดเปิด modal/ดูรูป/ตั้งแท็บ/คัดลอกลิงก์/อ่านเงื่อนไข static** และไม่มี production API สำหรับ OTP 123456, สลับตัวตน demo, จำลองชำระ หรือจำลองส่งถึง

## 13. หลักฐานและสถานะเอกสาร

การเลือก route, DTO, enum range และ coding style เป็นการออกแบบของโครงการ ส่วนข้อเท็จจริงเรื่อง framework/provider อ้างอิงเอกสารหลัก:

1. [ASP.NET Core — Controllers and automatic validation](https://learn.microsoft.com/en-us/aspnet/core/web-api/?view=aspnetcore-10.0)
2. [Microsoft — Exception handling best practices](https://learn.microsoft.com/en-us/dotnet/standard/exceptions/best-practices-for-exceptions)
3. [Stripe — Webhook signature, event handling](https://docs.stripe.com/webhooks)
4. [Stripe — Checkout fulfillment](https://docs.stripe.com/checkout/fulfillment.md?ui=full-page)
5. [Stripe — PromptPay refunds and confirmed refund status](https://docs.stripe.com/payments/promptpay)
6. [Stripe — Idempotent requests and key retention](https://docs.stripe.com/api/idempotent_requests)
7. [Microsoft — Controller unit tests vs framework integration tests](https://learn.microsoft.com/en-us/aspnet/core/mvc/controllers/testing?view=aspnetcore-10.0)

เอกสารนี้ตรวจความสอดคล้องกับ UI/schema และตรวจรูปแบบตัวอย่าง ไม่ได้สร้าง Controller/service จริง ไม่ได้รัน .NET build/xUnit/Stripe/PostgreSQL integration จากเอกสารนี้ ให้เอเจนต์ที่จะ implement ใช้ acceptance rules ใน AGENTS.md ต่อ

## 14. Error catalog — แหล่งกำหนด enum และ HTTP status

ไฟล์ `ApiErrorCode.cs` กำหนด explicit int ทุก member ค่าตารางนี้ต้องตรงกับ HTTP mapper กลางของ implementation เลข 9000 เป็น system failure ส่วน 9001–9011 เป็นข้อผิดพลาด protocol/validation ที่รู้จัก ไม่ใช่ข้ออ้างให้ catch Exception แล้วแปลงเป็น 9001

| ช่วง | หมวด |
|---|---|
| 1000–1999 | Auth / สมัครสมาชิก |
| 2000–2999 | ความพร้อมผู้ขาย/บัญชีรับเงิน |
| 3000–3999 | สินค้าและรูป |
| 4000–4999 | Order/quote/ผู้รับ |
| 5000–5999 | Payment/refund |
| 6000–6999 | การจัดส่ง |
| 7000–7999 | ตรวจรับและปัญหา |
| 8000–8999 | จ่ายผู้ขาย |
| 9000–9999 | System/protocol |

ไม่สร้าง code สำหรับทุก exception message; เพิ่มเมื่อ UI/ธุรกิจต้องจัดการต่างกันจริง รหัส internal เช่น PaymentAmountMismatch/PayoutNotEligible ใช้กับ service/งานเจ้าหน้าที่ด้วย ไม่ใช่เปิด public endpoint ใหม่ทุก code และไม่ส่ง error code ไปให้ webhook retry ทั้งที่บันทึกเงินจริงและจัดการ outcome แล้ว

| Code | Enum member | HTTP | ความหมาย |
|---:|---|---:|---|
| 1001 | `OtpInvalid` | 422 | รหัส OTP หรือ challenge ไม่ถูกต้อง |
| 1002 | `OtpExpired` | 410 | OTP หมดอายุ |
| 1003 | `OtpAttemptsExceeded` | 429 | ลอง OTP ครบจำนวนที่อนุญาต |
| 1004 | `OtpResendTooSoon` | 429 | ยังไม่ถึงเวลาส่ง OTP ใหม่ |
| 1005 | `PhoneNumberInvalid` | 422 | รูปแบบเบอร์โทรไม่ถูกต้อง |
| 1006 | `RegistrationTokenInvalid` | 401 | หลักฐานสมัครสมาชิกไม่ถูกต้องหรือหมดอายุ |
| 1007 | `TermsAcceptanceRequired` | 422 | ยังไม่ยอมรับข้อกำหนดสมัครสมาชิก |
| 1008 | `PolicyVersionChanged` | 409 | เวอร์ชันเงื่อนไขที่ส่งมาไม่ตรงหรือไม่รับแล้ว |
| 1009 | `DisplayNameInvalid` | 422 | ชื่อที่แสดงไม่ผ่านเงื่อนไข |
| 1010 | `AuthenticationRequired` | 401 | ต้องเข้าสู่ระบบหรือ session หมดอายุ |
| 1011 | `AccountUnavailable` | 403 | บัญชีถูกระงับหรือปิดใช้งาน |
| 1012 | `AuthRateLimitExceeded` | 429 | เกินข้อจำกัดการใช้ OTP/การเข้าสู่ระบบ |
| 2001 | `SellerVerificationRequired` | 409 | ผู้ขายยังไม่ผ่านการยืนยัน |
| 2002 | `PayoutAccountRequired` | 409 | ยังไม่มีบัญชีรับเงินที่ใช้งานได้ |
| 2003 | `PayoutAccountNotVerified` | 409 | บัญชีรับเงินยังไม่ผ่านตรวจสอบ |
| 3001 | `ProductNotFound` | 404 | ไม่พบสินค้าหรือไม่มีสิทธิ์อ่านรายการส่วนตัวนี้ |
| 3002 | `ProductUnavailable` | 409 | สินค้าถูกจอง ขายแล้ว หรือไม่พร้อมซื้อ |
| 3003 | `ProductRevisionConflict` | 409 | ข้อมูลหรือรูปสินค้ามีเวอร์ชันใหม่ |
| 3004 | `ProductIncomplete` | 422 | ข้อมูลสำหรับเปิดขายไม่ครบ |
| 3005 | `ProductNotEditable` | 409 | สถานะสินค้าไม่อนุญาตให้แก้ไข |
| 3006 | `ProductTitleInvalid` | 422 | ชื่อสินค้าไม่ผ่านเงื่อนไข |
| 3007 | `ProductDescriptionInvalid` | 422 | รายละเอียดสินค้าไม่ผ่านเงื่อนไข |
| 3008 | `ProductConditionInvalid` | 422 | สภาพสินค้าไม่ถูกต้อง |
| 3009 | `ProductDefectsInvalid` | 422 | ตัวเลือกหรือรายละเอียดตำหนิไม่สอดคล้อง |
| 3010 | `ProductPriceInvalid` | 422 | ราคาหรือค่าส่งไม่ผ่านเงื่อนไข |
| 3011 | `ProductPhotoRequired` | 422 | ต้องมีรูปสินค้าอย่างน้อยหนึ่งรูป |
| 3012 | `ProductPhotoLimitExceeded` | 422 | จำนวนรูปเกินที่กำหนด |
| 3013 | `ProductPhotoInvalid` | 422 | ไฟล์รูปเสีย ชนิดไม่รองรับ หรือพิกเซลเกินกำหนด |
| 3014 | `ProductPhotoNotFound` | 404 | ไม่พบรูปในสินค้านี้ |
| 3015 | `ProductPhotoOrderInvalid` | 422 | ชุดหรือลำดับ photoIds ไม่ครบหรือมีซ้ำ |
| 3016 | `ProductDefectPhotoRequired` | 422 | ต้องมีรูปตำหนิเมื่อแจ้งว่ามีตำหนิ |
| 3017 | `ProductPhotoCaptionInvalid` | 422 | คำบรรยายรูปยาวหรือรูปแบบไม่ถูกต้อง |
| 4001 | `OrderNotFound` | 404 | ไม่พบคำสั่งซื้อหรือไม่มีสิทธิ์อ่าน |
| 4002 | `CannotBuyOwnProduct` | 422 | ซื้อสินค้าของตนเองไม่ได้ |
| 4003 | `QuoteInvalid` | 422 | quote ไม่ถูกต้องหรือถูกแก้ไข |
| 4004 | `QuoteExpired` | 409 | quote หมดอายุสำหรับการสร้างคำสั่งซื้อใหม่ |
| 4005 | `AgreementAcceptanceRequired` | 422 | ยังไม่ยืนยันข้อตกลงหรือผลตรวจรับ |
| 4006 | `OrderStateConflict` | 409 | สถานะคำสั่งซื้อไม่อนุญาตการกระทำนี้ |
| 4007 | `OrderReservationExpired` | 409 | ช่วงจองสำหรับชำระเงินหมดแล้ว |
| 4008 | `RecipientNameInvalid` | 422 | ชื่อผู้รับไม่ผ่านเงื่อนไข |
| 4009 | `RecipientPhoneInvalid` | 422 | เบอร์ผู้รับไม่ถูกต้อง |
| 4010 | `RecipientAddressInvalid` | 422 | ที่อยู่ผู้รับไม่ผ่านเงื่อนไข |
| 4011 | `ExistingOrderConflict` | 409 | มีคำสั่งซื้อเดิมแต่ข้อมูลที่ส่งซ้ำต่างจากข้อตกลง |
| 5001 | `PaymentNotFound` | 404 | ไม่พบ payment ของคำสั่งซื้อนี้ |
| 5002 | `PaymentMethodUnavailable` | 422 | วิธีชำระนี้ไม่เปิดให้ใช้ |
| 5003 | `PaymentAlreadyApplied` | 409 | คำสั่งซื้อมีเงินที่ใช้ชำระแล้ว |
| 5004 | `PaymentAttemptInProgress` | 409 | มี attempt ที่ยังรอผล ห้ามสร้างซ้ำ |
| 5005 | `PaymentIdempotencyConflict` | 409 | ใช้ idempotency key เดิมกับข้อมูลคนละคำขอ |
| 5006 | `PaymentOutcomeUnconfirmed` | 409 | ผล payment เดิมยังไม่ยืนยัน จึงยังเริ่มใหม่ไม่ได้ |
| 5007 | `PaymentAmountUnsupported` | 422 | ยอดนี้อยู่นอกช่วงที่วิธีชำระรองรับ |
| 5008 | `PaymentFailed` | 422 | ผู้ให้บริการยืนยันว่าการชำระไม่สำเร็จ |
| 5009 | `PaymentAmountMismatch` | 409 | ยอดหรือสกุลเงินที่รับจริงไม่ตรงกับข้อตกลง |
| 5010 | `PaymentRefundNotAllowed` | 409 | สถานะเงินจริงไม่อนุญาตให้คืนตามคำขอนี้ |
| 6001 | `ShipmentCarrierInvalid` | 422 | ขนส่งไม่อยู่ในรายการที่รองรับ |
| 6002 | `ShipmentTrackingInvalid` | 422 | เลขพัสดุไม่ผ่านเงื่อนไข |
| 6003 | `ShipmentAlreadySubmitted` | 409 | มีข้อมูลจัดส่งเดิมที่ต่างจากคำขอใหม่ |
| 6004 | `ShipmentDeliveryUnverified` | 409 | ยังไม่มีหลักฐานส่งถึงที่ระบบตรวจยืนยัน |
| 7001 | `InspectionNotStarted` | 409 | ยังไม่ถึงช่วงตรวจรับ |
| 7002 | `InspectionPeriodEnded` | 409 | สิ้นสุดช่วงตรวจรับแล้ว |
| 7003 | `OrderIssueAlreadyOpen` | 409 | มีปัญหาเปิดอยู่และข้อความคำขอใหม่ไม่ตรง |
| 7004 | `OrderIssueDescriptionInvalid` | 422 | รายละเอียดปัญหาไม่ผ่านเงื่อนไข |
| 7005 | `OrderIssueNotFound` | 404 | ไม่พบปัญหาที่ให้ตัดสิน |
| 7006 | `OrderIssueAlreadyResolved` | 409 | ปัญหาถูกตัดสินแล้ว |
| 7007 | `OrderIssueResolutionInvalid` | 422 | ผลตัดสินปัญหาไม่ถูกต้อง |
| 7008 | `OrderIssueBlocksRelease` | 409 | มีปัญหาที่ต้องระงับการเริ่มจ่ายเงิน |
| 8001 | `PayoutNotEligible` | 409 | ยังไม่ผ่านเงื่อนไขจ่ายผู้ขาย |
| 8002 | `PayoutAlreadySucceeded` | 409 | จ่ายให้ผู้ขายสำเร็จแล้ว |
| 8003 | `PayoutAttemptInProgress` | 409 | มีคำสั่งจ่ายกำลังทำงาน |
| 8004 | `PayoutOutcomeUnconfirmed` | 409 | ผลจ่ายเดิมไม่ชัด จึงสั่งจ่ายใหม่ไม่ได้ |
| 8005 | `PayoutFailed` | 409 | ผู้ให้บริการยืนยันว่าการจ่ายไม่สำเร็จ |
| 9000 | `UnexpectedSystemError` | 500 | ข้อผิดพลาดระบบที่ไม่คาดหมาย ไม่เปิดเผยรายละเอียดให้ client |
| 9001 | `RequestValidationFailed` | 400 | JSON/ชนิดข้อมูล/required field/cursor/parameter ไม่ถูกต้อง |
| 9002 | `AccessDenied` | 403 | ตัวตนนี้ไม่มีสิทธิ์ทำ action ที่ขอ |
| 9003 | `RouteNotFound` | 404 | ไม่มี API route นี้ |
| 9004 | `HttpMethodNotAllowed` | 405 | route นี้ไม่รองรับ HTTP method ที่ใช้ |
| 9005 | `RequestBodyTooLarge` | 413 | request หรือไฟล์ใหญ่เกินกำหนด |
| 9006 | `UnsupportedMediaType` | 415 | Content-Type ไม่รองรับ |
| 9007 | `RateLimitExceeded` | 429 | เรียก API เกินข้อจำกัดทั่วไป |
| 9008 | `CsrfValidationFailed` | 403 | CSRF token ไม่ถูกต้องหรือขาดหาย |
| 9009 | `WebhookSignatureInvalid` | 400 | ลายเซ็น webhook ไม่ผ่าน |
| 9010 | `IntegrationEventInvalid` | 400 | event ไม่ถูกต้องหรือผิด environment |
| 9011 | `IdempotencyKeyRequired` | 400 | ต้องมี idempotency key ที่รูปแบบถูกต้อง |
