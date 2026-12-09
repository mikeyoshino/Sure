using Sure.Mobile.Core;

namespace Sure.Mobile.Core.Tests
{
    public sealed class ProductEditFieldsTests
    {
        [Fact]
        public void HasUnsavedChanges_WhenTitleOrPriceEdited_PreventsSilentPhotoReload()
        {
            ProductEditFields saved = Fields();
            ProductEditFields edited = Fields();
            edited.Title = "new title";
            edited.PriceText = "1,500.00";

            Assert.True(edited.HasUnsavedChangesComparedTo(saved));
        }

        [Fact]
        public void HasUnsavedChanges_WhenCaptionOrDefectSelectionEdited_PreventsSilentPhotoReload()
        {
            ProductEditFields saved = Fields();
            ProductEditFields edited = Fields();
            edited.Captions[Guid.Empty] = "changed";
            Assert.True(edited.HasUnsavedChangesComparedTo(saved));

            edited.Captions[Guid.Empty] = "original";
            edited.DefectPhotoIds = [Guid.Empty];
            Assert.True(edited.HasUnsavedChangesComparedTo(saved));
        }

        [Fact]
        public void HasUnsavedChanges_WhenNoFieldsEdited_DoesNotRequireDiscard()
        {
            Assert.False(Fields().HasUnsavedChangesComparedTo(Fields()));
        }

        [Fact]
        public void HasUnsavedChanges_WhenDigitalCategoryOrGameChanges_KeepsDraftEdits()
        {
            ProductEditFields saved = Fields();
            saved.DigitalCategory = "game_account";
            ProductEditFields edited = Fields();
            edited.DigitalCategory = "game_item";

            Assert.True(edited.HasUnsavedChangesComparedTo(saved));

            edited.DigitalCategory = "game_account";
            edited.GameId = Guid.NewGuid();
            Assert.True(edited.HasUnsavedChangesComparedTo(saved));
        }

        private static ProductEditFields Fields()
        {
            return new ProductEditFields
            {
                Title = "old title",
                Description = "description",
                Condition = "good",
                HasDefects = false,
                PriceText = "1,234.50",
                ShippingText = "0.00",
                Captions = new Dictionary<Guid, string?> { [Guid.Empty] = "original" },
                DefectPhotoIds = []
            };
        }
    }
}
