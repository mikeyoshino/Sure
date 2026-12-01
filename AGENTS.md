# Sure — กฎสำหรับเอเจนต์ที่เขียน Backend

วันที่กำหนด: 1 ธันวาคม 2569 · สถานะ: ข้อกำหนดสำหรับเริ่ม implementation

ใช้กับ API ของ Sure ตาม UI ปัจจุบันและ schema 10 ตารางใน `sure-product-schema.md` / `sure-normalized-schema.sql` อ่าน `sure-api-contract.md` และ `ApiErrorCode.cs` ประกอบก่อนแก้ API เอกสารนี้ยังไม่ใช่หลักฐานว่ามี backend หรือว่า build/test ผ่านแล้ว

## 1. โครงสร้าง API

- ใช้ ASP.NET Core Controller ที่สืบทอด `ControllerBase` พร้อม `[ApiController]`, `[Route]` และ `[HttpGet]` / `[HttpPost]` / `[HttpPut]` / `[HttpDelete]`
- ห้ามใช้ Minimal API สำหรับ business endpoints: ไม่ใช้ `MapGet`, `MapPost`, `MapPut`, `MapPatch`, `MapDelete` หรือ `MapMethods` เพื่อประกาศ endpoint ของระบบนี้
- ใช้ `AddControllers()` และ `MapControllers()` ได้ เป็นการลงทะเบียน Controller ไม่ใช่การเขียน Minimal API
- Controller รับ/ตรวจรูปแบบ request, เรียก service, แปลงผลเป็น HTTP response ส่วนกฎธุรกิจและ transaction อยู่ใน service
- แยก Request DTO / Response DTO จาก database entity ห้ามรับ entity จาก client โดยตรง ห้ามส่ง entity ทั้งก้อนออก API
- API ไม่จำเป็นต้องมีหนึ่ง Controller ต่อหนึ่งตาราง ให้รวมข้อมูลตามหน้าที่ เช่น `OrdersController` ส่งข้อมูล order, agreement, shipment, payment, issue และ payout สำหรับหน้าติดตามรายการ
- ใช้ interface เฉพาะขอบเขตที่ต้องแยกหรือทดแทนในการทดสอบ เช่น service, payment gateway, carrier gateway, clock ไม่เพิ่ม layer, generic repository หรือ framework ภายในโดยไม่มีความจำเป็น
- เวอร์ชันแพ็กเกจใช้ stable ที่เข้ากับ target framework ของ repository และล็อกเวอร์ชัน ไม่คัดลอก prerelease จากตัวอย่างเอกสารโดยอัตโนมัติ

## 2. รูปแบบภาษาและการตั้งชื่อ

คำว่า class ตัวใหญ่ในงานนี้หมายถึง PascalCase เช่น `OrdersController`

| สิ่งที่ตั้งชื่อ | รูปแบบ | ตัวอย่าง |
|---|---|---|
| Class / interface / enum / enum member | PascalCase | `OrderService`, `IOrderService`, `ApiErrorCode.OrderNotFound` |
| Method / public property | PascalCase | `CreateAsync`, `OrderId` |
| Private instance field | `_camelCase` | `_orderService`, `_logger` |
| Parameter / local variable | camelCase | `orderId`, `request`, `order` |
| JSON field | camelCase | `orderId`, `itemPriceMinor` |
| Database column | snake_case ตาม schema | `order_id`, `item_price_minor` |

- ทุก control-flow block ต้องมี `{}` แม้มีคำสั่งเดียว: `if`, `else`, `for`, `foreach`, `while`, `using`, `try`, `catch`, `finally`
- ใช้ block namespace และ class/constructor แบบปกติ ไม่ใช้ primary constructor
- ไม่ใช้ expression-bodied method / property / constructor, switch expression หรือ ternary เพื่อเขียน business branching ให้ใช้ `if/else`, `switch` statement และ `foreach` ที่อ่านลำดับได้
- ไม่ย่อหลายคำสั่งอยู่บรรทัดเดียว ไม่ minify C#
- Lambda ที่จำเป็นกับ framework registration หรือ delegate ใช้ block body `{ ... }` ส่วน expression tree ที่ API เช่น LINQ provider หรือ mocking library บังคับให้ใช้ อนุญาตเฉพาะจุดนั้นและเขียนให้สั้น ห้ามใช้ข้อยกเว้นนี้กลับไปเขียน expression-bodied business methods
- ใช้ `async/await` สำหรับ I/O และลงท้าย method ด้วย `Async`; ไม่ใช้ `.Result`, `.Wait()` หรือ `async void` ใน API/service
- รับและส่งต่อ `CancellationToken` ไปยัง I/O; ธุรกรรมที่ส่งออกไปยังผู้ให้บริการแล้วต้องมีวิธีกู้ผลแม้ request ฝั่งผู้ใช้ถูกยกเลิก
- ใช้ `DateTimeOffset` สำหรับ instant และ clock ที่ทดแทนได้ในการทดสอบ เก็บ/ส่งเวลา UTC; UI แสดงเวลาไทย
- เงินใช้ `long` หน่วยสตางค์ ไม่ใช้ `float` / `double`; คำนวณใน `checked` หรือใช้ชนิดที่ไม่ overflow ก่อนตรวจกลับเข้า range

## 3. Dependency injection แบบ constructor ปกติ

รับ dependency ใน constructor ของ class และเก็บใน `private readonly` field

```csharp
public sealed class OrdersController : ControllerBase
{
    private readonly IOrderService _orderService;
    private readonly ILogger<OrdersController> _logger;

    public OrdersController(
        IOrderService orderService,
        ILogger<OrdersController> logger)
    {
        _orderService = orderService;
        _logger = logger;
    }
}
```

ห้าม inject service ผ่าน action parameter, `[FromServices]`, `[FromKeyedServices]`, property injection, `HttpContext.RequestServices` หรือ service locator ส่วน `[FromBody]`, `[FromRoute]`, `[FromQuery]`, `[FromForm]`, `[FromHeader]` และ `CancellationToken` เป็นข้อมูล request จึงรับใน action ได้ [1]

## 4. Response contract เดียวกัน

สำเร็จ:

```json
{ "success": true, "data": { "orderId": "7b20a646-015e-43cf-9120-034e65008a28" } }
```

ไม่สำเร็จ:

```json
{ "success": false, "code": 1001 }
```

- Success มีเฉพาะ `success` และ `data`; failure มีเฉพาะ `success` และ `code`
- `data` ต้องเป็น object เสมอ รายการใช้ `{ "items": [] }` และงานไม่มีข้อมูลคืนใช้ `{}`
- `T` ของ success response ต้องเป็น DTO object ไม่ใช้ string, array หรือ collection เป็น `T` โดยตรง ให้ห่อรายการใน DTO ที่มี `Items`
- ไม่เพิ่ม `message`, `errors`, `stackTrace`, `traceId` หรือ `data: null` ใน failure โดยไม่แก้ contract ที่ตกลงไว้ UI แปลข้อความจาก code
- `code` เป็น JSON number และมาจาก `ApiErrorCode : int` กำหนดค่าทุก member ชัดเจน ห้ามใช้เลขลอยใน Controller และห้ามนำเลขเดิมไปเปลี่ยนความหมาย
- Failure DTO ให้ใช้ `int Code` แล้ว cast จาก enum ณ response boundary เพื่อไม่ถูก global string-enum converter เปลี่ยนเป็นข้อความ
- ใช้ HTTP status ตามเหตุผล: 400/401/403/404/409/410/413/415/422/429 สำหรับข้อผิดพลาดที่กำหนดไว้; 500 สำหรับ system error ไม่ส่ง HTTP 200 ครอบ failure ทุกประเภท
- Success ใช้ 200, 201 หรือ 202 ตาม contract ไม่ใช้ 204 เพราะต้องมี envelope
- ให้มี response header `X-Correlation-Id` สำหรับตาม log; ค่าที่ client ส่งมาต้องถูกตรวจขนาด/รูปแบบหรือสร้างใหม่ ห้ามรับข้อความอิสระไป log โดยตรง
- รักษา header ตาม HTTP เช่น `Retry-After`, `Allow` และ authentication challenge ที่จำเป็น ไม่แทน header เหล่านี้ด้วย body

### Response ที่ framework สร้างก่อนเข้า action

ต้อง configure และทดสอบให้ JSON API responses ที่แอปควบคุมได้ใช้ envelope เดียวกัน:

| จุดตอบกลับ | ข้อกำหนด |
|---|---|
| Model binding / invalid JSON / validation | ตั้ง `InvalidModelStateResponseFactory`; คืนรหัส validation หรือ business validator ที่ map ไว้ |
| Authentication / authorization | 401/403 เป็น JSON ตาม contract ไม่มี HTML login |
| Route / method | 404/405 ตาม contract และคง `Allow` เมื่อเกี่ยวข้อง |
| Upload / content type | 413/415 ที่แอปจัดการได้ตาม contract |
| CSRF / rate limit | 403/429 ตาม contract และคง `Retry-After` |
| MVC client error mapping | ไม่ให้ค่าเริ่มต้น `ProblemDetails` หลุดออกมา |
| Unhandled exception | Global exception handler คืน HTTP 500 และ `UnexpectedSystemError = 9000` |

`[ApiController]` มี automatic validation response ก่อนเข้า action จึงใช้ Controller catch อย่างเดียวไม่ครบ [2] ขอบเขต envelope ไม่ครอบคลุม network ขาด, reverse proxy ที่ปฏิเสธก่อนถึงแอป, invalid HTTP ที่ server รับไม่ได้ หรือ connection ที่ยกเลิกแล้ว

## 5. Business error และ system error

### Business error

เหตุผลที่ระบบรู้จัก เช่น OTP ผิด, สินค้าถูกจอง, revision เปลี่ยน, พ้นเวลาตรวจรับ ให้ใช้ `BusinessException` ที่ถือ `ApiErrorCode` และแปลง HTTP status ด้วย mapper กลางตามตารางใน API contract

ตรวจเงื่อนไขด้วย `if` ก่อนสั่งงานเมื่อทำได้ ไม่ใช้ exception ของฐานข้อมูลแทน validation ปกติ หากฐานข้อมูลปฏิเสธด้วย constraint ที่รู้จักจาก race condition ให้แปลงเฉพาะ constraint นั้นเป็น business error; ห้ามแปลง database exception ทุกชนิดเป็น “ข้อมูลไม่ถูกต้อง”

### System error

ข้อผิดพลาดที่ไม่คาดหมาย เช่น database ล่ม ให้ Controller/request boundary ใช้ `_logger.LogError(ex, ...)` แล้ว **throw exception ใหม่พร้อม inner exception** ตามตัวอย่าง ไม่กลืน error เป็นผลสำเร็จ

```csharp
[ApiController]
[Authorize]
[Route("api/v1/orders")]
public sealed class OrdersController : ControllerBase
{
    private readonly IOrderService _orderService;
    private readonly ILogger<OrdersController> _logger;

    public OrdersController(
        IOrderService orderService,
        ILogger<OrdersController> logger)
    {
        _orderService = orderService;
        _logger = logger;
    }

    [HttpGet("{orderId:guid}")]
    public async Task<IActionResult> GetByIdAsync(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        try
        {
            // Service ตรวจ current member + ownership ภายในด้วย
            OrderResponse data = await _orderService.GetByIdAsync(
                orderId,
                cancellationToken);

            return Ok(new ApiSuccessResponse<OrderResponse>(data));
        }
        catch (BusinessException ex)
        {
            int httpStatus = BusinessErrorHttpStatus.Get(ex.Code);

            return StatusCode(
                httpStatus,
                new ApiFailureResponse(ex.Code));
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to read order {OrderId}.",
                orderId);

            throw new RequestProcessingException(
                "Failed to read order.",
                ex);
        }
    }
}

public sealed class ApiSuccessResponse<T> where T : class
{
    public bool Success { get; }
    public T Data { get; }

    public ApiSuccessResponse(T data)
    {
        if (data == null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        Success = true;
        Data = data;
    }
}

public sealed class ApiFailureResponse
{
    public bool Success { get; }
    public int Code { get; }

    public ApiFailureResponse(ApiErrorCode code)
    {
        Success = false;
        Code = (int)code;
    }
}

public sealed class BusinessException : Exception
{
    public ApiErrorCode Code { get; }

    public BusinessException(ApiErrorCode code)
        : base(code.ToString())
    {
        Code = code;
    }
}

public sealed class RequestProcessingException : Exception
{
    public RequestProcessingException(
        string message,
        Exception innerException)
        : base(message, innerException)
    {
    }
}
```

ตัวอย่างนี้เป็นรูปแบบอ้างอิง ต้องเติม using, namespace, DTO/interface, status mapper และ global handler ในโครงการจริง ไม่ใช่ไฟล์ backend ที่รันแล้ว

- `RequestProcessingException` เป็น exception ใหม่ที่สืบทอด `Exception`; ใช้แทนการโยน `new Exception` เปล่าเพื่อให้ global handler รู้ว่า boundary บันทึก log แล้ว
- ห้าม `throw ex;` และห้าม `throw new Exception(ex.Message);` เพราะทำข้อมูลต้นเหตุสูญหาย ให้เก็บ original exception ใน `InnerException` [3]
- Request cancellation ที่ caller ยกเลิกเป็นข้อยกเว้นเฉพาะ ใช้ `throw;` ตามตัวอย่าง ไม่ log เป็นระบบเสียและไม่พยายามส่ง JSON ลง connection ที่ปิดแล้ว ส่วน dependency timeout ที่ไม่ใช่ request cancellation ยังต้องจัดการเป็น system failure หรือสถานะรอตรวจผลตาม operation
- ไม่บังคับ catch-and-log ทุก repository/service หากไม่ได้ recover หรือเพิ่มบริบทที่จำเป็น ให้ไหลถึง request boundary และ log ครั้งเดียว
- Global handler พบ `RequestProcessingException` ให้ map เป็น 500/9000 โดยไม่ log ซ้ำ; exception ที่ยังไม่เคย log ให้ handler ใช้ `_logger` บันทึก ตรวจ framework diagnostics ของเวอร์ชันที่ใช้เพื่อไม่บันทึก error ซ้ำ
- ถ้า response เริ่มส่งแล้ว ห้ามเขียน envelope ใหม่ทับ
- Background worker ใช้หลักเดียวกันที่ขอบเขตหนึ่ง job: business outcome จัดการตามกรณี, system failure log + wrap แล้วให้ worker runner จัด retry/reconciliation ไม่ retry การจ่ายเงินด้วย key ใหม่แบบสุ่ม
- Log แบบ structured ใช้รหัส resource / correlation; ห้าม log OTP, token, cookie, card data, หมายเลขบัญชีเต็ม, ที่อยู่, request body หรือ provider payload ดิบ ตรวจ/redact exception ของ SDK ที่อาจแนบข้อมูลเหล่านี้ด้วย

## 6. ข้อกำหนดธุรกิจที่ห้ามตัดทิ้ง

1. สมาชิกหนึ่งคนซื้อและขายได้ ไม่แยก user role ถาวรตามปุ่ม buyer/seller ใน demo และไม่รับ buyerId/sellerId จาก client เพื่อเลือกสิทธิ์
2. Public share token ใช้อ่านสินค้าเท่านั้น ไม่ใช่สิทธิ์อ่าน order, ที่อยู่, เบอร์ผู้ซื้อ หรือบัญชีรับเงิน
3. ทุกการแก้ข้อมูล/รูป/คำบรรยาย/ตำหนิ/ลำดับรูปต้องตรวจและเพิ่ม product revision ใน transaction เดียวกัน
4. Publish ต้องมีข้อมูลครบ รูป 1–6 รูป และเมื่อมีตำหนิต้องมีคำอธิบายพร้อมรูปตำหนิอย่างน้อยหนึ่งรูป
5. ตาม UI สร้างลิงก์ก่อนผ่าน verification ได้ แต่ checkout/payment ต้องตรวจ seller และบัญชีรับเงินที่ verified/active; draft ไม่มีข้อมูลตรวจยืนยันปลอม
6. สร้าง order, immutable agreement และ shipment recipient ใน transaction เดียวกัน ราคามาจาก server quote ไม่เชื่อยอดที่ client คำนวณ
7. Snapshot ต้องอ้างไฟล์รูป bytes เดิม การลบรูปจากรายการปัจจุบันห้ามลบไฟล์ที่ยังเป็นหลักฐาน order
8. ธุรกรรม payment/payout ต้องมี idempotency และฐานข้อมูล/lock รองรับ ห้ามเชื่อ redirect, client callback หรือปุ่มจำลองว่าเงินสำเร็จ
9. `paid_at` คือรับเงินที่ provider ยืนยัน; `applied_at` คือเงินที่รับใช้ชำระ order นี้ ต้องไม่ fulfill/pay ซ้ำเมื่อพบเงินจริงซ้ำ
10. `delivered_at` ต้องมาจากขนส่ง/การตรวจสอบของระบบที่เชื่อถือได้ และไม่เลื่อนเวลาเมื่อรับ event ซ้ำ กำหนดตรวจรับ = เวลาส่งถึง + ชั่วโมงใน agreement
11. การ confirm, แจ้งปัญหา, หมดเวลาตรวจรับ และเริ่ม payout ต้องตัดสินภายใต้ lock เดียวกัน ตรวจ open issue และ eligibility ล่าสุดอีกครั้ง
12. `completed` / `release_eligible_at` ไม่ได้หมายความว่าเงินถึงบัญชีผู้ขายแล้ว; อ่านผลจาก payout ที่ provider ยืนยัน
13. เงินเข้าบริษัทจาก PSP settlement กับเงินที่บริษัทจ่ายผู้ขายเป็นคนละเหตุการณ์ อย่านำ seller payout ไปใช้เป็น PSP settlement โดยอัตโนมัติ
14. การตัดสิน `refund_buyer` ไม่เท่ากับคืนสำเร็จ ไม่เปลี่ยน payment เป็น refunded จนผู้ให้บริการยืนยัน และไม่เปิดขายชิ้นเดิมอัตโนมัติหลังเคยส่งแล้ว
    Partial refund หรือยอดเงินจริงเปลี่ยนจากภายนอก UI ต้อง hold/reconcile ก่อน payout แม้ payment.status ยัง succeeded; wrong-currency receipt ที่ schema THB เก็บตรง ๆ ไม่ได้ต้อง durable quarantine โดยไม่เปลี่ยนสกุลเงินให้ผิดข้อเท็จจริง
15. ช่วง MVP นี้ไม่เพิ่ม wallet, cart, chat, partial refund, split shipment, ledger หรือ table ใหม่เพียงเพราะเผื่ออนาคต ถ้าพบข้อจำกัดต้องอธิบายให้ตรงกับงานที่ผู้ใช้สั่ง

## 7. xUnit และหลักฐานก่อนบอกว่างานเสร็จ

ใช้ xUnit สำหรับ unit tests; `[Fact]` สำหรับกรณีเดี่ยวและ `[Theory]` สำหรับชุดกรณี [4] ยึดเวอร์ชัน stable ที่โครงการเลือก ไม่เพิ่ม coverage เปอร์เซ็นต์เพื่อบังคับ test ที่ไม่มีประโยชน์

| ส่วนที่เปลี่ยน | สิ่งที่ต้องทดสอบ |
|---|---|
| Controller | Success shape/status; business code/status; system log + wrapper และ `InnerException`; request cancellation |
| Business rules | Ownership, state transition, revision, snapshot, deadline และการบล็อกเมื่อมี issue |
| Money | ค่าธรรมเนียม/การปัดเศษ/ยอดรวมและขอบเขตจำนวนเงิน; ไม่ใช้ floating-point |
| Error catalog | เลขไม่ซ้ำ, HTTP mapping ครบ, JSON code เป็น integer |
| Provider adapter | signature, event ซ้ำ/มาผิดลำดับ, ยอด/สกุลเงินไม่ตรง, timeout แล้วไม่สั่งใหม่ด้วย key ใหม่ |

Unit tests ไม่เรียก SMS, Stripe, ธนาคาร, storage หรือ database จริง ใช้ fake/mock ที่จำเป็นและ clock ที่ควบคุมได้ ชื่อ test เช่น `GetByIdAsync_WhenOrderDoesNotBelongToMember_ReturnsOrderNotFound` ใช้ Arrange / Act / Assert ไม่ทดสอบ private method หรือ implementation รายบรรทัด

เพิ่ม integration tests เฉพาะความเสี่ยงที่ unit tests พิสูจน์ไม่ได้:

- Pipeline validation/auth/route/CSRF/rate-limit/global-error ยังคง envelope เดียวกัน
- Concurrent checkout, duplicate payment และ payout ใช้ PostgreSQL test instance ที่มี constraint/transaction semantics จริง ไม่ใช้ in-memory fake มาอ้างว่าพิสูจน์ lock แล้ว
- การสร้าง order + agreement + shipment ต้อง rollback พร้อมกันเมื่อเกิด failure

Controller unit test ไม่ได้เรียก routing, model binding และ filters จึงทดแทน pipeline integration tests ไม่ได้ [5]

ก่อนส่ง implementation ให้ build และรัน tests ที่เกี่ยวข้องตาม SDK/runner ของ repository รายงานคำสั่ง ผล และข้อจำกัดที่เกิดขึ้นจริง ห้ามเขียนว่า “ผ่าน” หากยังไม่ได้รัน งานที่เป็นเอกสารอย่างเดียวไม่ต้องสร้าง backend หรือ test suite ขึ้นมาเพื่อรายงานว่าทดสอบแล้ว

## 8. เกณฑ์รับงานของเอเจนต์

- Endpoint ตรง contract พร้อมสิทธิ์เข้าถึงและ DTO ที่จำเป็นเท่านั้น
- Controller + constructor DI + braces + naming ตรงกฎ
- ทั้ง success/business/system/framework errors ใช้ contract ที่กำหนด
- Transaction, ownership, concurrency, idempotency และ immutable evidence ครบสำหรับ flow ที่แก้
- เพิ่มหรือแก้ xUnit tests ของพฤติกรรมที่เปลี่ยนและตรวจ gate ที่จำเป็น
- รายงานสิ่งที่เปลี่ยน ผลตรวจ และสิ่งที่ยังไม่รองรับจริง ไม่เพิ่ม scope เงียบ ๆ

## แหล่งอ้างอิงหลักการ

กฎรูปแบบภาษาและ response เป็นข้อตกลงของโครงการตามผู้ใช้ ไม่ใช่ข้อบังคับของ framework

1. [Microsoft — Controller dependency injection](https://learn.microsoft.com/en-us/aspnet/core/mvc/controllers/dependency-injection?view=aspnetcore-10.0)
2. [Microsoft — Controller-based web APIs / automatic validation](https://learn.microsoft.com/en-us/aspnet/core/web-api/?view=aspnetcore-10.0)
3. [Microsoft — Exception best practices](https://learn.microsoft.com/en-us/dotnet/standard/exceptions/best-practices-for-exceptions)
4. [xUnit — Getting started](https://xunit.net/docs/getting-started/v3/getting-started)
5. [Microsoft — Controller unit testing boundaries](https://learn.microsoft.com/en-us/aspnet/core/mvc/controllers/testing?view=aspnetcore-10.0)
