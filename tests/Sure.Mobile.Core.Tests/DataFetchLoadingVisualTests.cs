namespace Sure.Mobile.Core.Tests
{
    public sealed class DataFetchLoadingVisualTests
    {
        [Theory]
        [InlineData("Pages/OrdersPage.xaml.cs", "กำลังโหลดรายการ...")]
        [InlineData("Pages/ProductsPage.xaml.cs", "กำลังโหลดสินค้า...")]
        [InlineData("Pages/DealPage.xaml.cs", "กำลังโหลดข้อมูลสินค้าจากระบบ...")]
        [InlineData("Pages/DealTermsPage.xaml.cs", "กำลังโหลดข้อตกลงตามเวอร์ชันของสินค้านี้...")]
        [InlineData("Pages/CheckoutPage.xaml.cs", "กำลังตรวจสอบใบเสนอราคาจากระบบ...")]
        [InlineData("Pages/OrderDetailPage.xaml.cs", "กำลังโหลดสถานะจากระบบ...")]
        [InlineData("Pages/ProductEditorPage.xaml.cs", "Begin(\"กำลังโหลดสินค้าล่าสุด...\")")]
        public void FetchingData_ShowsSpinnerWithoutVisibleProgressText(
            string relativePath, string progressText)
        {
            string source = File.ReadAllText(FindMobilePath(relativePath));

            Assert.DoesNotContain(progressText, source);
            Assert.Contains("Loading.IsVisible = true;", source);
            Assert.Contains("Loading.IsRunning = true;", source);
            Assert.Contains("Message.Text = \"\";", source);
        }

        [Fact]
        public void TransactionActions_RetainProgressText()
        {
            string checkout = File.ReadAllText(FindMobilePath("Pages/CheckoutPage.xaml.cs"));
            string editor = File.ReadAllText(FindMobilePath("Pages/ProductEditorPage.xaml.cs"));
            string order = File.ReadAllText(FindMobilePath("Pages/OrderDetailPage.xaml.cs"));

            Assert.Contains("กำลังสร้างคำสั่งซื้อ...", checkout);
            Assert.Contains("กำลังบันทึกข้อมูลส่งมอบ...", editor);
            Assert.Contains("กำลังตรวจสอบสิทธิ์และเปิดข้อมูล...", order);
        }

        [Fact]
        public void DealTerms_RetryAppearsOnlyAfterFetchFailure()
        {
            string xaml = File.ReadAllText(FindMobilePath("Pages/DealTermsPage.xaml"));
            string source = File.ReadAllText(FindMobilePath("Pages/DealTermsPage.xaml.cs"));

            Assert.Contains("x:Name=\"RetryButton\"", xaml);
            Assert.Contains("RetryButton.IsVisible = false;", source);
            Assert.Contains("RetryButton.IsVisible = true;", source);
        }

        private static string FindMobilePath(string relativePath)
        {
            DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                string path = Path.Combine(directory.FullName, "src", "Sure.Mobile",
                    relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path))
                {
                    return path;
                }

                directory = directory.Parent;
            }

            throw new FileNotFoundException(relativePath);
        }
    }
}
