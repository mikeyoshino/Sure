using Sure.Api.Features.Members;
using Sure.Api.Features.Products;

namespace Sure.Api.Tests.Members
{
    public sealed class DashboardSnapshotReaderTests
    {
        [Fact]
        public void Read_WhenSnapshotHasImmutableStorageKey_ResolvesCoverFromPhotoReader()
        {
            FakePhotoReader photos = new FakePhotoReader();
            DashboardSnapshotReader reader = new DashboardSnapshotReader(photos);

            (string title, string? photoUrl, string productType) = reader.Read(
                """{"title":"Original title","photos":[{"storage_key":"immutable/photo-1"}]}""");

            Assert.Equal("Original title", title);
            Assert.Equal("physical", productType);
            Assert.Equal("https://images.example.org/immutable/photo-1", photoUrl);
            Assert.Equal("immutable/photo-1", photos.LastKey);
        }

        [Fact]
        public void Read_WhenAgreementEvidenceUsesCamelCaseStorageKey_ResolvesCover()
        {
            FakePhotoReader photos = new FakePhotoReader();
            DashboardSnapshotReader reader = new DashboardSnapshotReader(photos);

            (string title, string? photoUrl, string productType) = reader.Read(
                """{"title":"At checkout","photos":[{"photoId":"b4211517-c014-45bb-a6a7-6b3dbef192db","storageKey":"immutable/order-photo","sortOrder":1,"caption":null,"isDefect":false}]}""");

            Assert.Equal("At checkout", title);
            Assert.Equal("physical", productType);
            Assert.Equal("immutable/order-photo", photos.LastKey);
            Assert.Equal("https://images.example.org/immutable/order-photo", photoUrl);
        }

        [Fact]
        public void Read_WhenDevelopmentPhotoReaderReturnsLocalRoute_PreservesRoute()
        {
            LocalPhotoReader photos = new LocalPhotoReader();
            DashboardSnapshotReader reader = new DashboardSnapshotReader(photos);

            (string title, string? photoUrl, string productType) = reader.Read(
                """{"title":"[DEV TEST] Camera","photos":[{"storageKey":"immutable-photo"}]}""");

            Assert.Equal("[DEV TEST] Camera", title);
            Assert.Equal("physical", productType);
            Assert.Equal("/photos/immutable-photo", photoUrl);
        }

        [Theory]
        [InlineData(
            """{"title":"Digital","productType":"digital","photos":[]}""", "digital")]
        [InlineData(
            """{"title":"Legacy","photos":[{"storageKey":"immutable-photo"}]}""", "physical")]
        [InlineData(
            """{"title":"Physical","productType":"physical","photos":[{"storageKey":"immutable-photo"}]}""",
            "physical")]
        public void Read_WhenProductTypeIsPresentOrLegacy_UsesSnapshotType(
            string snapshot, string expectedType)
        {
            DashboardSnapshotReader reader = new DashboardSnapshotReader(new FakePhotoReader());

            var result = reader.Read(snapshot);

            Assert.Equal(expectedType, result.ProductType);
        }

        [Theory]
        [InlineData(
            """{"title":"Unknown","productType":"other","photos":[{"storageKey":"immutable-photo"}]}""")]
        [InlineData(
            """{"title":"Digital","productType":"digital","photos":[{"storageKey":"immutable-photo"}]}""")]
        public void Read_WhenSnapshotTypeIsInvalid_FailsClosed(string snapshot)
        {
            DashboardSnapshotReader reader = new DashboardSnapshotReader(new FakePhotoReader());

            Assert.Throws<InvalidOperationException>(() => reader.Read(snapshot));
        }

        private sealed class FakePhotoReader : IProductPhotoReader
        {
            public string? LastKey { get; private set; }

            public string GetReadUrl(string immutableStorageKey)
            {
                LastKey = immutableStorageKey;
                return "https://images.example.org/" + immutableStorageKey;
            }
        }

        private sealed class LocalPhotoReader : IProductPhotoReader
        {
            public string GetReadUrl(string immutableStorageKey)
            {
                return "/photos/" + immutableStorageKey;
            }
        }
    }
}
