using System.Globalization;
using Sure.Mobile.Core;

namespace Sure.Mobile.Pages
{
    internal static class FlowUi
    {
        internal static string Baht(long minor)
        {
            return "฿" + MoneyAmount.FormatBaht(minor);
        }

        internal static string ThaiTime(DateTimeOffset instant)
        {
            return instant.ToOffset(TimeSpan.FromHours(7)).ToString(
                "dd MMM yyyy HH:mm น.", CultureInfo.GetCultureInfo("th-TH"));
        }

        internal static string ThaiTime(DateTimeOffset? instant)
        {
            if (!instant.HasValue)
            {
                return "ยังไม่มีผลยืนยัน";
            }
            return ThaiTime(instant.Value);
        }

        internal static string Error<T>(ApiResult<T> result) where T : class
        {
            if (result.ErrorCode == 3003)
            {
                return "มีการแก้ไขสินค้านี้จากที่อื่น (409) กรุณาโหลดข้อมูลล่าสุดก่อนบันทึก";
            }
            if (result.ErrorCode == 9008)
            {
                return "การยืนยันคำขอหมดอายุ กรุณาลองอีกครั้ง";
            }
            if (result.ErrorCode == 1010)
            {
                return "เซสชันหมดอายุ กรุณากลับหน้าหลักและเข้าสู่ระบบใหม่";
            }
            if (result.ErrorCode == 5002)
            {
                return "ระบบชำระเงินจริงยังไม่พร้อมใช้งาน";
            }
            if (result.ErrorCode == 3001)
            {
                return "ไม่พบสินค้านี้หรือลิงก์ไม่พร้อมใช้งาน";
            }
            if (result.ErrorCode.HasValue)
            {
                string? orderError = OrderErrorText.Get(result.ErrorCode.Value);
                if (orderError != null)
                {
                    return orderError;
                }
                string? productError = ProductErrorText.Get(result.ErrorCode.Value);
                if (productError != null)
                {
                    return productError;
                }
            }
            if (result.FailureKind == ApiFailureKind.Network)
            {
                return "เครือข่ายไม่พร้อมหรือใบรับรอง HTTPS ไม่ตรง กรุณาลองอีกครั้ง";
            }
            if (result.FailureKind == ApiFailureKind.Protocol)
            {
                return "ข้อมูลจากระบบไม่ถูกต้อง กรุณาลองอีกครั้ง";
            }
            if (result.ErrorCode.HasValue)
            {
                return $"ดำเนินการไม่ได้ (รหัส {result.ErrorCode.Value}) กรุณาตรวจสอบข้อมูล/สถานะแล้วลองใหม่";
            }
            return "ไม่สามารถดำเนินการได้ กรุณาลองใหม่";
        }

        internal static async Task RefreshCsrfAsync(
            SureApiClient client, int? code, CancellationToken cancellationToken)
        {
            if (code == 9008)
            {
                await client.BootstrapAsync(cancellationToken);
            }
        }

        internal static async Task AddPhotoAsync(
            Layout parent, SureApiClient client, string url, CancellationToken cancellationToken)
        {
            ApiResult<PhotoBytesResponse> result = await client.GetPhotoBytesAsync(url, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (result.IsSuccess && result.Data != null)
            {
                byte[] bytes = result.Data.Bytes;
                Image image = new Image
                {
                    Source = ImageSource.FromStream(() =>
                    {
                        return new MemoryStream(bytes, false);
                    }),
                    HeightRequest = 190,
                    Aspect = Aspect.AspectFit
                };
                SemanticProperties.SetDescription(image, "รูปสินค้า");
                parent.Children.Add(image);
            }
            else
            {
                parent.Children.Add(new Label
                {
                    Text = "ไม่สามารถแสดงรูปนี้ได้",
                    TextColor = (Color)Application.Current!.Resources["Error"]
                });
            }
        }
    }
}
