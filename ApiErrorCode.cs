// Sure API contract v1. Explicit values are stable public API identifiers.
// Project rule: serialize ApiFailureResponse.Code as int, not an enum name.
// This file is a contract artifact; it is not an implemented API.
namespace Sure.Api.Contracts
{
    public enum ApiErrorCode : int
    {
        // Authentication and registration
        // HTTP 422: รหัส OTP หรือ challenge ไม่ถูกต้อง
        OtpInvalid = 1001,
        // HTTP 410: OTP หมดอายุ
        OtpExpired = 1002,
        // HTTP 429: ลอง OTP ครบจำนวนที่อนุญาต
        OtpAttemptsExceeded = 1003,
        // HTTP 429: ยังไม่ถึงเวลาส่ง OTP ใหม่
        OtpResendTooSoon = 1004,
        // HTTP 422: รูปแบบเบอร์โทรไม่ถูกต้อง
        PhoneNumberInvalid = 1005,
        // HTTP 401: หลักฐานสมัครสมาชิกไม่ถูกต้องหรือหมดอายุ
        RegistrationTokenInvalid = 1006,
        // HTTP 422: ยังไม่ยอมรับข้อกำหนดสมัครสมาชิก
        TermsAcceptanceRequired = 1007,
        // HTTP 409: เวอร์ชันเงื่อนไขที่ส่งมาไม่ตรงหรือไม่รับแล้ว
        PolicyVersionChanged = 1008,
        // HTTP 422: ชื่อที่แสดงไม่ผ่านเงื่อนไข
        DisplayNameInvalid = 1009,
        // HTTP 401: ต้องเข้าสู่ระบบหรือ session หมดอายุ
        AuthenticationRequired = 1010,
        // HTTP 403: บัญชีถูกระงับหรือปิดใช้งาน
        AccountUnavailable = 1011,
        // HTTP 429: เกินข้อจำกัดการใช้ OTP/การเข้าสู่ระบบ
        AuthRateLimitExceeded = 1012,
        DigitalDeliveryReauthenticationRequired = 1013,

        // Seller readiness
        // HTTP 409: ผู้ขายยังไม่ผ่านการยืนยัน
        SellerVerificationRequired = 2001,
        // HTTP 409: ยังไม่มีบัญชีรับเงินที่ใช้งานได้
        PayoutAccountRequired = 2002,
        // HTTP 409: บัญชีรับเงินยังไม่ผ่านตรวจสอบ
        PayoutAccountNotVerified = 2003,

        // Products and photos
        // HTTP 404: ไม่พบสินค้าหรือไม่มีสิทธิ์อ่านรายการส่วนตัวนี้
        ProductNotFound = 3001,
        // HTTP 409: สินค้าถูกจอง ขายแล้ว หรือไม่พร้อมซื้อ
        ProductUnavailable = 3002,
        // HTTP 409: ข้อมูลหรือรูปสินค้ามีเวอร์ชันใหม่
        ProductRevisionConflict = 3003,
        // HTTP 422: ข้อมูลสำหรับเปิดขายไม่ครบ
        ProductIncomplete = 3004,
        // HTTP 409: สถานะสินค้าไม่อนุญาตให้แก้ไข
        ProductNotEditable = 3005,
        // HTTP 422: ชื่อสินค้าไม่ผ่านเงื่อนไข
        ProductTitleInvalid = 3006,
        // HTTP 422: รายละเอียดสินค้าไม่ผ่านเงื่อนไข
        ProductDescriptionInvalid = 3007,
        // HTTP 422: สภาพสินค้าไม่ถูกต้อง
        ProductConditionInvalid = 3008,
        // HTTP 422: ตัวเลือกหรือรายละเอียดตำหนิไม่สอดคล้อง
        ProductDefectsInvalid = 3009,
        // HTTP 422: ราคาหรือค่าส่งไม่ผ่านเงื่อนไข
        ProductPriceInvalid = 3010,
        // HTTP 422: ต้องมีรูปสินค้าอย่างน้อยหนึ่งรูป
        ProductPhotoRequired = 3011,
        // HTTP 422: จำนวนรูปเกินที่กำหนด
        ProductPhotoLimitExceeded = 3012,
        // HTTP 422: ไฟล์รูปเสีย ชนิดไม่รองรับ หรือพิกเซลเกินกำหนด
        ProductPhotoInvalid = 3013,
        // HTTP 404: ไม่พบรูปในสินค้านี้
        ProductPhotoNotFound = 3014,
        // HTTP 422: ชุดหรือลำดับ photoIds ไม่ครบหรือมีซ้ำ
        ProductPhotoOrderInvalid = 3015,
        // HTTP 422: ต้องมีรูปตำหนิเมื่อแจ้งว่ามีตำหนิ
        ProductDefectPhotoRequired = 3016,
        // HTTP 422: คำบรรยายรูปยาวหรือรูปแบบไม่ถูกต้อง
        ProductPhotoCaptionInvalid = 3017,
        DigitalProductPhotosNotAllowed = 3018,

        // Game catalog
        GameNameInvalid = 3101,
        GameUnavailable = 3102,

        // Orders and agreement
        // HTTP 404: ไม่พบคำสั่งซื้อหรือไม่มีสิทธิ์อ่าน
        OrderNotFound = 4001,
        // HTTP 422: ซื้อสินค้าของตนเองไม่ได้
        CannotBuyOwnProduct = 4002,
        // HTTP 422: quote ไม่ถูกต้องหรือถูกแก้ไข
        QuoteInvalid = 4003,
        // HTTP 409: quote หมดอายุสำหรับการสร้างคำสั่งซื้อใหม่
        QuoteExpired = 4004,
        // HTTP 422: ยังไม่ยืนยันข้อตกลงหรือผลตรวจรับ
        AgreementAcceptanceRequired = 4005,
        // HTTP 409: สถานะคำสั่งซื้อไม่อนุญาตการกระทำนี้
        OrderStateConflict = 4006,
        // HTTP 409: ช่วงจองสำหรับชำระเงินหมดแล้ว
        OrderReservationExpired = 4007,
        // HTTP 422: ชื่อผู้รับไม่ผ่านเงื่อนไข
        RecipientNameInvalid = 4008,
        // HTTP 422: เบอร์ผู้รับไม่ถูกต้อง
        RecipientPhoneInvalid = 4009,
        // HTTP 422: ที่อยู่ผู้รับไม่ผ่านเงื่อนไข
        RecipientAddressInvalid = 4010,
        // HTTP 409: มีคำสั่งซื้อเดิมแต่ข้อมูลที่ส่งซ้ำต่างจากข้อตกลง
        ExistingOrderConflict = 4011,
        DigitalTradingNotEnabled = 4012,

        // Payments and refunds
        // HTTP 404: ไม่พบ payment ของคำสั่งซื้อนี้
        PaymentNotFound = 5001,
        // HTTP 422: วิธีชำระนี้ไม่เปิดให้ใช้
        PaymentMethodUnavailable = 5002,
        // HTTP 409: คำสั่งซื้อมีเงินที่ใช้ชำระแล้ว
        PaymentAlreadyApplied = 5003,
        // HTTP 409: มี attempt ที่ยังรอผล ห้ามสร้างซ้ำ
        PaymentAttemptInProgress = 5004,
        // HTTP 409: ใช้ idempotency key เดิมกับข้อมูลคนละคำขอ
        PaymentIdempotencyConflict = 5005,
        // HTTP 409: ผล payment เดิมยังไม่ยืนยัน จึงยังเริ่มใหม่ไม่ได้
        PaymentOutcomeUnconfirmed = 5006,
        // HTTP 422: ยอดนี้อยู่นอกช่วงที่วิธีชำระรองรับ
        PaymentAmountUnsupported = 5007,
        // HTTP 422: ผู้ให้บริการยืนยันว่าการชำระไม่สำเร็จ
        PaymentFailed = 5008,
        // HTTP 409: ยอดหรือสกุลเงินที่รับจริงไม่ตรงกับข้อตกลง
        PaymentAmountMismatch = 5009,
        // HTTP 409: สถานะเงินจริงไม่อนุญาตให้คืนตามคำขอนี้
        PaymentRefundNotAllowed = 5010,

        // Shipping
        // HTTP 422: ขนส่งไม่อยู่ในรายการที่รองรับ
        ShipmentCarrierInvalid = 6001,
        // HTTP 422: เลขพัสดุไม่ผ่านเงื่อนไข
        ShipmentTrackingInvalid = 6002,
        // HTTP 409: มีข้อมูลจัดส่งเดิมที่ต่างจากคำขอใหม่
        ShipmentAlreadySubmitted = 6003,
        // HTTP 409: ยังไม่มีหลักฐานส่งถึงที่ระบบตรวจยืนยัน
        ShipmentDeliveryUnverified = 6004,

        // Private digital delivery
        DigitalDeliveryContentRequired = 6101,
        DigitalDeliveryContentInvalid = 6102,
        DigitalDeliveryUnavailable = 6103,
        DigitalDeliveryNotReady = 6104,
        DigitalDeliveryRetentionExpired = 6105,
        DigitalDeliveryNotApplicable = 6106,

        // Inspection and issues
        // HTTP 409: ยังไม่ถึงช่วงตรวจรับ
        InspectionNotStarted = 7001,
        // HTTP 409: สิ้นสุดช่วงตรวจรับแล้ว
        InspectionPeriodEnded = 7002,
        // HTTP 409: มีปัญหาเปิดอยู่และข้อความคำขอใหม่ไม่ตรง
        OrderIssueAlreadyOpen = 7003,
        // HTTP 422: รายละเอียดปัญหาไม่ผ่านเงื่อนไข
        OrderIssueDescriptionInvalid = 7004,
        // HTTP 404: ไม่พบปัญหาที่ให้ตัดสิน
        OrderIssueNotFound = 7005,
        // HTTP 409: ปัญหาถูกตัดสินแล้ว
        OrderIssueAlreadyResolved = 7006,
        // HTTP 422: ผลตัดสินปัญหาไม่ถูกต้อง
        OrderIssueResolutionInvalid = 7007,
        // HTTP 409: มีปัญหาที่ต้องระงับการเริ่มจ่ายเงิน
        OrderIssueBlocksRelease = 7008,

        // Seller payouts
        // HTTP 409: ยังไม่ผ่านเงื่อนไขจ่ายผู้ขาย
        PayoutNotEligible = 8001,
        // HTTP 409: จ่ายให้ผู้ขายสำเร็จแล้ว
        PayoutAlreadySucceeded = 8002,
        // HTTP 409: มีคำสั่งจ่ายกำลังทำงาน
        PayoutAttemptInProgress = 8003,
        // HTTP 409: ผลจ่ายเดิมไม่ชัด จึงสั่งจ่ายใหม่ไม่ได้
        PayoutOutcomeUnconfirmed = 8004,
        // HTTP 409: ผู้ให้บริการยืนยันว่าการจ่ายไม่สำเร็จ
        PayoutFailed = 8005,

        // System and protocol
        // HTTP 500: ข้อผิดพลาดระบบที่ไม่คาดหมาย ไม่เปิดเผยรายละเอียดให้ client
        UnexpectedSystemError = 9000,
        // HTTP 400: JSON/ชนิดข้อมูล/required field/cursor/parameter ไม่ถูกต้อง
        RequestValidationFailed = 9001,
        // HTTP 403: ตัวตนนี้ไม่มีสิทธิ์ทำ action ที่ขอ
        AccessDenied = 9002,
        // HTTP 404: ไม่มี API route นี้
        RouteNotFound = 9003,
        // HTTP 405: route นี้ไม่รองรับ HTTP method ที่ใช้
        HttpMethodNotAllowed = 9004,
        // HTTP 413: request หรือไฟล์ใหญ่เกินกำหนด
        RequestBodyTooLarge = 9005,
        // HTTP 415: Content-Type ไม่รองรับ
        UnsupportedMediaType = 9006,
        // HTTP 429: เรียก API เกินข้อจำกัดทั่วไป
        RateLimitExceeded = 9007,
        // HTTP 403: CSRF token ไม่ถูกต้องหรือขาดหาย
        CsrfValidationFailed = 9008,
        // HTTP 400: ลายเซ็น webhook ไม่ผ่าน
        WebhookSignatureInvalid = 9009,
        // HTTP 400: event ไม่ถูกต้องหรือผิด environment
        IntegrationEventInvalid = 9010,
        // HTTP 400: ต้องมี idempotency key ที่รูปแบบถูกต้อง
        IdempotencyKeyRequired = 9011,
    }
}
