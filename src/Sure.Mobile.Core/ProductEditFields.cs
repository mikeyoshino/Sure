namespace Sure.Mobile.Core
{
    public sealed class ProductEditFields
    {
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? Condition { get; set; }
        public bool? HasDefects { get; set; }
        public string? DefectsDescription { get; set; }
        public string? PriceText { get; set; }
        public string? ShippingText { get; set; }
        public string? DigitalCategory { get; set; }
        public Guid? GameId { get; set; }
        public Guid[] DefectPhotoIds { get; set; } = [];
        public Dictionary<Guid, string?> Captions { get; set; } = [];

        public static ProductEditFields FromProduct(ProductResponse product)
        {
            ProductEditFields fields = new ProductEditFields
            {
                Title = product.Title,
                Description = product.Description,
                Condition = product.Condition,
                HasDefects = product.HasDefects,
                DefectsDescription = product.DefectsDescription,
                PriceText = product.ItemPriceMinor.HasValue
                    ? MoneyAmount.FormatBaht(product.ItemPriceMinor.Value) : null,
                ShippingText = product.ShippingFeeMinor.HasValue
                    ? MoneyAmount.FormatBaht(product.ShippingFeeMinor.Value) : null,
                DigitalCategory = product.DigitalDetails?.DigitalCategory,
                GameId = product.DigitalDetails?.GameId,
                DefectPhotoIds = product.Photos.Where(photo => photo.IsDefect)
                    .Select(photo => photo.Id).ToArray()
            };
            foreach (PhotoResponse photo in product.Photos)
            {
                fields.Captions.Add(photo.Id, photo.Caption);
            }
            return fields;
        }

        public bool HasUnsavedChangesComparedTo(ProductEditFields baseline)
        {
            if (Normalize(Title) != Normalize(baseline.Title) ||
                Normalize(Description) != Normalize(baseline.Description) ||
                Condition != baseline.Condition ||
                HasDefects != baseline.HasDefects ||
                Normalize(DefectsDescription) != Normalize(baseline.DefectsDescription) ||
                Normalize(PriceText) != Normalize(baseline.PriceText) ||
                Normalize(ShippingText) != Normalize(baseline.ShippingText) ||
                DigitalCategory != baseline.DigitalCategory ||
                GameId != baseline.GameId ||
                !DefectPhotoIds.Order().SequenceEqual(baseline.DefectPhotoIds.Order()) ||
                Captions.Count != baseline.Captions.Count)
            {
                return true;
            }

            foreach (KeyValuePair<Guid, string?> caption in Captions)
            {
                if (!baseline.Captions.TryGetValue(caption.Key, out string? original) ||
                    Normalize(caption.Value) != Normalize(original))
                {
                    return true;
                }
            }
            return false;
        }

        private static string? Normalize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }
            return text.Trim();
        }
    }
}
