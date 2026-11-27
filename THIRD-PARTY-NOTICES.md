# Third-party notices

FinBud uses these third-party packages (from NuGet), in addition to the vendored libraries noted in
`FinBud/FinBud.csproj`.

| Package | Version | Licence | Upstream |
|---|---|---|---|
| StbImageSharp | 2.30.16 | Unlicense OR MIT | https://github.com/StbSharp/StbImageSharp |
| StbImageWriteSharp | 1.16.7 | Public domain (per its upstream README; the NuGet package carries no licence metadata) | https://github.com/StbSharp/StbImageWriteSharp |

StbImageSharp decodes JPEG, BMP and PNG receipt images; StbImageWriteSharp encodes the PNGs that JPEG and BMP
receipts are converted to. Both are C# ports of Sean Barrett's stb_image and stb_image_write
(https://github.com/nothings/stb).
