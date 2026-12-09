using System.Runtime.InteropServices;

namespace Sure.Api.Features.Games
{
    // ICU4C 72.1 (Unicode 15.0), loaded from the pinned app dependency, not OS globalization.
    internal static unsafe class CatalogUnicode
    {
        private const int BufferOverflow = 15;
        private static readonly nint Library;
        private static readonly nint Nfkc;
        private static readonly delegate* unmanaged[Cdecl]<nint, char*, int, char*, int, int*, int> Normalize;
        private static readonly delegate* unmanaged[Cdecl]<char*, int, char*, int, uint, int*, int> FoldCase;
        private static readonly delegate* unmanaged[Cdecl]<int, sbyte> Category;
        private static readonly delegate* unmanaged[Cdecl]<int, sbyte> WhiteSpace;

        static CatalogUnicode()
        {
            string nativeName = "libicuuc.so.72.1.0.3";
            string dataName = "libicudata.so.72.1.0.3";
            if (OperatingSystem.IsWindows())
            {
                nativeName = "icuuc72.dll";
                dataName = "icudt72.dll";
            }

            const DllImportSearchPath searchPath = DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories;
            nint data = NativeLibrary.Load(dataName, typeof(CatalogUnicode).Assembly, searchPath);
            Library = NativeLibrary.Load(nativeName, typeof(CatalogUnicode).Assembly, searchPath);
            var setCommonData = (delegate* unmanaged[Cdecl]<nint, int*, void>)Export("udata_setCommonData");
            int error = 0;
            setCommonData(NativeLibrary.GetExport(data, "icudt72_dat"), &error);
            ThrowOnError(error);
            var getUnicodeVersion = (delegate* unmanaged[Cdecl]<byte*, void>)Export("u_getUnicodeVersion");
            byte* version = stackalloc byte[4];
            getUnicodeVersion(version);
            if (version[0] != 15 || version[1] != 0 || version[2] != 0 || version[3] != 0)
            {
                throw new InvalidOperationException("The catalog requires Unicode 15.0 data.");
            }

            var getNfkc = (delegate* unmanaged[Cdecl]<int*, nint>)Export("unorm2_getNFKCInstance");
            error = 0;
            Nfkc = getNfkc(&error);
            ThrowOnError(error);
            Normalize = (delegate* unmanaged[Cdecl]<nint, char*, int, char*, int, int*, int>)Export("unorm2_normalize");
            FoldCase = (delegate* unmanaged[Cdecl]<char*, int, char*, int, uint, int*, int>)Export("u_strFoldCase");
            Category = (delegate* unmanaged[Cdecl]<int, sbyte>)Export("u_charType");
            WhiteSpace = (delegate* unmanaged[Cdecl]<int, sbyte>)Export("u_isUWhiteSpace");
        }

        public static string NormalizeNfkc(string value)
        {
            return Transform(value, fold: false);
        }

        public static string FullCaseFold(string value)
        {
            return Transform(value, fold: true);
        }

        public static bool IsWhitespace(int scalar)
        {
            return WhiteSpace(scalar) != 0;
        }

        public static bool IsControl(int scalar)
        {
            return Category(scalar) == 15; // ICU U_CONTROL_CHAR
        }

        public static bool IsFormat(int scalar)
        {
            return Category(scalar) == 16; // ICU U_FORMAT_CHAR
        }

        private static nint Export(string name)
        {
            return NativeLibrary.GetExport(Library, name + "_72");
        }

        private static string Transform(string value, bool fold)
        {
            if (value.Length == 0)
            {
                return string.Empty;
            }

            char[] output = new char[value.Length];
            fixed (char* source = value)
            {
                while (true)
                {
                    int error = 0;
                    int length;
                    fixed (char* destination = output)
                    {
                        if (fold)
                        {
                            length = FoldCase(destination, output.Length, source, value.Length, 0, &error);
                        }
                        else
                        {
                            length = Normalize(Nfkc, source, value.Length, destination, output.Length, &error);
                        }
                    }

                    if (error == BufferOverflow)
                    {
                        output = new char[length];
                        continue;
                    }

                    ThrowOnError(error);
                    return new string(output, 0, length);
                }
            }
        }

        private static void ThrowOnError(int error)
        {
            if (error > 0)
            {
                throw new InvalidOperationException($"Catalog Unicode transformation failed (ICU status {error}).");
            }
        }
    }
}
