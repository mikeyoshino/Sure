namespace Sure.Mobile.Core
{
    public static class ProductErrorText
    {
        public static string? Get(int code)
        {
            switch (code)
            {
                case 3004:
                    return "ข้อมูลประกาศไม่ครบ: กรุณากรอกชื่อ รายละเอียด สภาพ ราคาและค่าจัดส่ง แล้วบันทึกก่อนสร้างลิงก์ (3004)";
                case 3009:
                    return "แจ้งว่ามีตำหนิแล้ว: กรุณากรอกคำอธิบายตำหนิและบันทึกข้อมูล (3009)";
                case 3011:
                    return "กรุณาเพิ่มรูปสินค้าอย่างน้อย 1 รูป (สูงสุด 6 รูป) ก่อนสร้างลิงก์ (3011)";
                case 3016:
                    return "แจ้งว่ามีตำหนิแล้ว: กรุณาเลือกรูปตำหนิอย่างน้อย 1 รูปและบันทึกข้อมูล (3016)";
                default:
                    return null;
            }
        }
    }
}
