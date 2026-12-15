using System.Buffers.Binary;
using System.IO.Compression;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

using Tars.Application.DTOs.Chat;
using Tars.Application.DTOs.Documents;
using Tars.Application.DTOs.Settings;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Application.Services;
using Tars.Domain.Catalog;
using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Enums;
using Tars.Domain.Exceptions;
using Tars.Infrastructure.DocumentProcessing.Brd;
using Tars.Infrastructure.External.Gemini;
using Tars.Infrastructure.External.Supabase;
using Tars.Infrastructure.Persistence;
using Tars.Infrastructure.Security;
namespace Tars.Api.Tests;

public class DocumentImageExtractionTests
{
    private static readonly byte[] Tiny1PixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    /// Creates a valid RGB PNG whose compressed zlib payload exceeds 4 KB for large images and stays tiny for small icons.
    private static byte[] MakePng(int width, int height, uint seed = 1)
    {
        var scanlineStride = 1 + width * 3;
        var raw = new byte[height * scanlineStride];
        uint state = seed * 747796405u + 2891336453u;
        for (var y = 0; y < height; y++)
        {
            raw[y * scanlineStride] = 0; // filter type None
            for (var x = 0; x < width * 3; x++)
            {
                state = state * 1664525u + 1013904223u;
                raw[y * scanlineStride + 1 + x] = (byte)(state >> 24);
            }
        }
        using var idat = new MemoryStream();
        using (var zlib = new ZLibStream(idat, CompressionLevel.NoCompression, leaveOpen: true))
            zlib.Write(raw, 0, raw.Length);

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // RGB
        WriteChunk(png, "IHDR"u8, ihdr);
        WriteChunk(png, "IDAT"u8, idat.ToArray());
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream dst, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBuf, data.Length);
        dst.Write(lenBuf);
        dst.Write(type);
        dst.Write(data);
        Span<byte> crcBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, PngCrc32(type, data));
        dst.Write(crcBuf);
    }

    private static uint PngCrc32(ReadOnlySpan<byte> type, byte[] data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (var b in type)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }

    /// Creates a minimal valid JPEG stream (SOI + APP0 + SOF0 with dimensions + SOS + >4KB entropy payload + EOI) accepted by PdfPig AddJpeg.
    private static byte[] MakeMinimalJpeg(int width, int height, int payloadBytes = 5000)
    {
        using var ms = new MemoryStream();
        // SOI + APP0 (JFIF)
        ms.Write([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00]);
        // DQT
        ms.Write([0xFF, 0xDB, 0x00, 0x43, 0x00]);
        for (var i = 0; i < 64; i++) ms.WriteByte(16);
        // SOF0 (8-bit, 3 components YCbCr)
        ms.Write([0xFF, 0xC0, 0x00, 0x11, 0x08]);
        Span<byte> dims = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(dims[..2], (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(dims[2..4], (ushort)width);
        ms.Write(dims);
        ms.Write([0x03, 0x01, 0x11, 0x00, 0x02, 0x11, 0x00, 0x03, 0x11, 0x00]);
        // SOS header
        ms.Write([0xFF, 0xDA, 0x00, 0x0C, 0x03, 0x01, 0x00, 0x02, 0x00, 0x03, 0x00, 0x00, 0x3F, 0x00]);
        for (var i = 0; i < payloadBytes; i++) ms.WriteByte((byte)(0x21 + (i % 90))); // avoid 0xFF marker byte
        // EOI
        ms.Write([0xFF, 0xD9]);
        return ms.ToArray();
    }

    [Fact]
    public async Task Pdf_extraction_keeps_diagrams_pairs_captions_strips_icons_and_header_logos()
    {
        var logo = MakePng(180, 120, seed: 11);      // repeats on all 3 pages -> stripped as header/watermark
        var icon = MakePng(64, 64, seed: 22);         // too small (<140x100) -> stripped
        var flowPng = MakePng(260, 160, seed: 33);    // valid diagram on page 1
        var formJpeg = MakeMinimalJpeg(320, 200);     // valid JPEG screenshot on page 2

        byte[] pdfBytes;
        using (var builder = new PdfDocumentBuilder())
        {
            var font = builder.AddStandard14Font(Standard14Font.Helvetica);
            var bold = builder.AddStandard14Font(Standard14Font.HelveticaBold);

            // Page 1: header logo + small icon + Cluster workflow diagram PNG + Figure caption
            var p1 = builder.AddPage(595, 842);
            p1.AddPng(logo, new PdfRectangle(40, 770, 200, 825));
            p1.AddText("04 Procedure 2 — Create a cluster", 15, new PdfPoint(50, 720), bold);
            p1.AddText("Open Masters > Cluster Master and click Add Cluster to configure a new cluster.", 10, new PdfPoint(50, 690), font);
            p1.AddPng(icon, new PdfRectangle(50, 640, 80, 670));
            p1.AddPng(flowPng, new PdfRectangle(50, 420, 360, 600));
            p1.AddText("Figure 1: Cluster approval workflow", 10, new PdfPoint(50, 400), font);

            // Page 2: repeated header logo + JPEG screenshot + Diagram caption
            var p2 = builder.AddPage(595, 842);
            p2.AddPng(logo, new PdfRectangle(40, 770, 200, 825));
            p2.AddText("Fill in depot mapping details and submit the cluster form for approval.", 10, new PdfPoint(50, 700), font);
            p2.AddJpeg(formJpeg, new PdfRectangle(50, 440, 380, 640));
            p2.AddText("Diagram 2: Cluster form screenshot", 10, new PdfPoint(50, 420), font);

            // Page 3: repeated header logo only + text so logo hits >= 3 pages
            var p3 = builder.AddPage(595, 842);
            p3.AddPng(logo, new PdfRectangle(40, 770, 200, 825));
            p3.AddText("Confirmation message appears once approved.", 10, new PdfPoint(50, 700), font);

            pdfBytes = builder.Build();
        }

        var reader = new BrdDocumentReader(
            new GeminiClientService(new StubHttpFactory(), Options.Create(new GeminiOptions { MockGemini = true }), NullLogger<GeminiClientService>.Instance),
            Options.Create(new GeminiOptions { MockGemini = true }),
            NullLogger<BrdDocumentReader>.Instance);

        var result = await reader.ReadAsync("Cluster Master - SOP.pdf", pdfBytes);

        // Header logo (3 pages) and small icon (64x64) must be stripped -> only flowPng + formJpeg remain
        Assert.Equal(2, result.Images.Count);
        Assert.Equal(1, result.Images[0].Page);
        Assert.Equal("image/png", result.Images[0].ContentType);
        Assert.Equal("Figure 1: Cluster approval workflow", result.Images[0].Caption);
        Assert.Equal("04 Procedure 2 — Create a cluster", result.Images[0].Section);

        Assert.Equal(2, result.Images[1].Page);
        Assert.Equal("image/jpeg", result.Images[1].ContentType);
        Assert.Equal("Diagram 2: Cluster form screenshot", result.Images[1].Caption);
        Assert.Equal("04 Procedure 2 — Create a cluster", result.Images[1].Section);

        var chunks = BrdChunker.Chunk(result.Blocks, images: result.Images);
        Assert.NotEmpty(chunks);
        Assert.Contains(chunks, c => c.ImageIndexes.Contains(0));
        Assert.Contains(chunks, c => c.ImageIndexes.Contains(1));
    }

    [Fact]
    public void BrdChunker_appends_visual_markers_only_when_caption_is_missing_from_chunk_text()
    {
        var blocks = new List<BrdBlock>
        {
            new(1, "04 Create flow", "Open Masters and click Add Cluster.", [0, 1])
        };
        var images = new List<BrdImage>
        {
            new(1, 1, "04 Create flow", "Diagram 1: Create cluster flow", "image/png", 400, 200, "hash1", Tiny1PixelPng, 100),
            new(1, 2, "04 Create flow", "Open Masters", "image/png", 400, 200, "hash2", Tiny1PixelPng, 250)
        };

        var chunks = BrdChunker.Chunk(blocks, images: images);
        var chunk = Assert.Single(chunks);
        Assert.Equal([0, 1], chunk.ImageIndexes);
        Assert.Contains("[Visual: Diagram 1: Create cluster flow]", chunk.Text);
        // "Open Masters" is already in chunk text, so no duplicate marker is appended for it
        Assert.DoesNotContain("[Visual: Open Masters]", chunk.Text);
    }

    [Fact]
    public void Docx_extraction_extracts_embedded_png_with_caption()
    {
        var diagramBytes = MakePng(220, 140, seed: 55);
        byte[] docxBytes;
        using (var ms = new MemoryStream())
        {
            using (var wordDoc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
            {
                var main = wordDoc.AddMainDocumentPart();
                var imgPart = main.AddImagePart(ImagePartType.Png);
                using (var s = new MemoryStream(diagramBytes)) imgPart.FeedData(s);
                var relId = main.GetIdOfPart(imgPart);

                main.Document = new Document(new Body(
                    new Paragraph(
                        new ParagraphProperties(new ParagraphStyleId { Val = "Heading1" }),
                        new Run(new Text("3.1 Leave Approval Flow"))),
                    new Paragraph(new Run(new Text("Review pending requests from your inbox."))),
                    new Paragraph(new Run(BuildDrawing(relId))),
                    new Paragraph(new Run(new Text("Diagram 1: Leave approval stages")))
                ));
                main.Document.Save();
            }
            docxBytes = ms.ToArray();
        }

        var read = DocxBrdReader.Read(docxBytes);
        var img = Assert.Single(read.Images);
        Assert.Equal("image/png", img.ContentType);
        Assert.Equal(220, img.Width);
        Assert.Equal(140, img.Height);
        Assert.Equal("Diagram 1: Leave approval stages", img.Caption);
        Assert.Equal("3.1 Leave Approval Flow", img.Section);
        Assert.Contains(read.Blocks, b => b.ImageIndexes.Contains(0));
    }

    [Fact]
    public void ParseGuideAnswer_parses_images_rejects_out_of_range_and_normalizes_invalid_steps()
    {
        const string json = """
            {
              "intent": "how_to",
              "inScope": true,
              "answer": "Follow these steps to create a cluster.",
              "steps": ["Open Cluster Master.", "Click Add Cluster.", "Enter store mapping and Save."],
              "images": [
                {"image": 1, "step": null, "caption": "End-to-end cluster flow"},
                {"image": "I2", "step": 2, "caption": "Add Cluster button"},
                {"image": 2, "step": 3, "caption": "Duplicate image ref ignored"},
                {"image": 3, "step": 99, "caption": "Out-of-range step coerced to null"},
                {"image": 9, "step": 1, "caption": "Out-of-range image dropped"}
              ],
              "usedSources": [1],
              "documents": []
            }
            """;

        var parsed = GeminiClientService.ParseGuideAnswer(json, excerptCount: 2, documentCount: 1, imageCount: 3);
        Assert.True(parsed.InScope);
        Assert.Equal(3, parsed.Steps.Count);
        Assert.NotNull(parsed.Images);
        Assert.Equal(3, parsed.Images!.Count);
        Assert.Equal((1, (int?)null, "End-to-end cluster flow"), (parsed.Images[0].Image, parsed.Images[0].Step, parsed.Images[0].Caption));
        Assert.Equal((2, (int?)2, "Add Cluster button"), (parsed.Images[1].Image, parsed.Images[1].Step, parsed.Images[1].Caption));
        Assert.Equal((3, (int?)null, "Out-of-range step coerced to null"), (parsed.Images[2].Image, parsed.Images[2].Step, parsed.Images[2].Caption));
    }

    [Fact]
    public void BuildAnswerImages_attaches_deterministic_fallback_diagrams_and_filters_unrelated_modules()
    {
        var candidates = new List<DocImageMeta>
        {
            new() { ImageId = 11, ModuleId = 15, DocumentName = "Cluster Master - SOP.pdf", PageNumber = 3, FigureOrder = 1, SectionTitle = "04 Create Cluster", Caption = "Cluster Master flow diagram" },
            new() { ImageId = 12, ModuleId = 15, DocumentName = "Cluster Master - SOP.pdf", PageNumber = 4, FigureOrder = 1, SectionTitle = "04 Create Cluster", Caption = "Add Cluster modal screenshot" },
            new() { ImageId = 99, ModuleId = 4, DocumentName = "Territory Requisition - SOP.pdf", PageNumber = 2, FigureOrder = 1, SectionTitle = "06 Territory", Caption = "Unrelated screen" }
        };
        var usedChunks = new List<ProjectChunk>
        {
            new() { ChunkId = 50, ModuleId = 15, ModuleName = "Cluster Master", DocumentName = "Cluster Master - SOP.pdf", ImageIdsJson = "[11,12]" }
        };

        // 1. Gemini left images empty -> safety fallback attaches up to 3 directly linked images (diagram -> null, screenshot -> step index)
        var emptyImgsAnswer = new GuideAnswer(true, "Use Cluster Master.", ["Open form.", "Fill stores.", "Save."], [1], KnowledgeIntents.HowTo, [], []);
        var attached = ChatRagService.BuildAnswerImages(emptyImgsAnswer, KnowledgeIntents.HowTo, candidates, usedChunks, activeModuleId: 15,
            m => $"http://localhost:5055/api/v1/doc-images/{m.ImageId}");

        Assert.Equal(2, attached.Count);
        Assert.Equal(11, attached[0].ImageId);
        Assert.Null(attached[0].StepNumber);
        Assert.Equal(12, attached[1].ImageId);
        Assert.NotNull(attached[1].StepNumber);

        // 2. Model tried to reference image I3 from module 4 while active module is 15 -> rejected
        var crossModAnswer = new GuideAnswer(true, "Use Cluster Master.", ["Step 1"], [1], KnowledgeIntents.HowTo, [],
            [new GuideImageRef(3, 1, "Should be blocked"), new GuideImageRef(1, null, "Cluster diagram")]);
        var filtered = ChatRagService.BuildAnswerImages(crossModAnswer, KnowledgeIntents.HowTo, candidates, usedChunks, activeModuleId: 15,
            m => $"http://localhost:5055/api/v1/doc-images/{m.ImageId}");
        var single = Assert.Single(filtered);
        Assert.Equal(11, single.ImageId);

        // 3. Lead chunk had no direct ImageIdsJson, but candidates hold screenshots for the same winning document -> fallback attaches them
        var chunkWithoutImageIds = new List<ProjectChunk>
        {
            new() { ChunkId = 51, ModuleId = 15, ModuleName = "Cluster Master", DocumentName = "Cluster Master - SOP.pdf", ImageIdsJson = null }
        };
        var docFallback = ChatRagService.BuildAnswerImages(emptyImgsAnswer, KnowledgeIntents.Information, candidates, chunkWithoutImageIds, activeModuleId: 15,
            m => $"http://localhost:5055/api/v1/doc-images/{m.ImageId}");
        Assert.Equal(2, docFallback.Count);
        Assert.All(docFallback, img => Assert.Equal("Cluster Master - SOP.pdf", img.DocumentName));
    }

    private static Drawing BuildDrawing(string relId) =>
        new(new DW.Inline(
            new DW.Extent { Cx = 990000L, Cy = 792000L },
            new DW.DocProperties { Id = 1U, Name = "Diagram 1" },
            new A.Graphic(new A.GraphicData(new PIC.Picture(
                new PIC.NonVisualPictureProperties(
                    new PIC.NonVisualDrawingProperties { Id = 0U, Name = "diagram.png" },
                    new PIC.NonVisualPictureDrawingProperties()),
                new PIC.BlipFill(new A.Blip { Embed = relId }, new A.Stretch(new A.FillRectangle())),
                new PIC.ShapeProperties(
                    new A.Transform2D(new A.Offset { X = 0L, Y = 0L }, new A.Extents { Cx = 990000L, Cy = 792000L }),
                    new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })
            )) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })));

    private sealed class StubHttpFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}

