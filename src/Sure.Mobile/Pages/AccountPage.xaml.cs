using Sure.Mobile.Core;

namespace Sure.Mobile.Pages
{
    public partial class AccountPage : ContentView
    {
        private readonly VisualTransition _sectionTransition = new VisualTransition();
        public event EventHandler? TermsRequested;
        public event EventHandler? PrivacyRequested;
        public event EventHandler? HelpRequested;
        public event EventHandler? LogoutRequested;

        public AccountPage()
        {
            InitializeComponent();
            ShowBank(false);
        }

        public void Present(MemberResponse member)
        {
            AccountNameLabel.Text = member.DisplayName;
            AccountPhoneLabel.Text = member.PhoneE164;
            ProfileNameLabel.Text = member.DisplayName;
            ProfilePhoneLabel.Text = member.PhoneE164;
            SellerReadinessLabel.Text = member.SellerReadiness.CanAcceptPayment
                ? "พร้อมรับชำระ" : "ยังไม่ยืนยันผู้ขาย";

            MaskedBankAccountResponse? account = member.ActiveBankAccount;
            if (account == null)
            {
                BankAccountLast4Label.Text = "ยังไม่มีบัญชีรับเงิน";
                BankReadinessLabel.Text = "ยังไม่มีช่องทางยืนยันบัญชีผู้ขายในแอปนี้";
            }
            else
            {
                BankAccountLast4Label.Text = $"ธนาคาร {account.BankCode} ···· {account.AccountLast4}";
                BankReadinessLabel.Text = account.IsActive &&
                    account.VerificationStatus == "verified" &&
                    member.SellerReadiness.CanAcceptPayment
                    ? "บัญชีพร้อมรับชำระ · ไม่ใช่หลักฐานการจ่ายเงิน"
                    : $"บัญชียังไม่พร้อมรับชำระ ({account.VerificationStatus})";
            }
        }

        public void ShowBank(bool showBank)
        {
            bool changed = BankSection.IsVisible != showBank;
            ProfileSection.IsVisible = !showBank;
            BankSection.IsVisible = showBank;
            ProfileTab.BackgroundColor = showBank ? Color.FromArgb("#F0EDFB") : Color.FromArgb("#3629B7");
            ProfileTab.TextColor = showBank ? Color.FromArgb("#35343D") : Colors.White;
            BankTab.BackgroundColor = showBank ? Color.FromArgb("#3629B7") : Color.FromArgb("#F0EDFB");
            BankTab.TextColor = showBank ? Colors.White : Color.FromArgb("#35343D");
            if (changed)
            {
                NativeMotion.Enter(showBank ? BankSection : ProfileSection, _sectionTransition);
            }
        }

        private void OnProfileClicked(object? sender, EventArgs e)
        {
            ShowBank(false);
        }

        private void OnBankClicked(object? sender, EventArgs e)
        {
            ShowBank(true);
        }

        private void OnTermsClicked(object? sender, EventArgs e)
        {
            NativeMotion.Tap(TermsRow);
            TermsRequested?.Invoke(this, EventArgs.Empty);
        }

        private void OnPrivacyClicked(object? sender, EventArgs e)
        {
            NativeMotion.Tap(PrivacyRow);
            PrivacyRequested?.Invoke(this, EventArgs.Empty);
        }

        private void OnHelpClicked(object? sender, EventArgs e)
        {
            NativeMotion.Tap(HelpRow);
            HelpRequested?.Invoke(this, EventArgs.Empty);
        }

        private void OnLogoutClicked(object? sender, EventArgs e)
        {
            LogoutRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
