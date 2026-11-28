using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

internal sealed class TextScreen : IDisposable
{
    private readonly Bitmap bitmap;
    private readonly Graphics graphics;
    private readonly StringFormat format;
    private readonly Font headerFont;
    private readonly Font titleFont;
    private readonly Font wrappedTitleFont;
    private readonly Font compactTitleFont;
    private readonly Font artistFont;
    private readonly byte[] pixels;
    private readonly float scale;
    private readonly float margin;
    private readonly float textWidth;
    private Track track;
    private List<string> titleLines = new List<string>();
    private Font layoutFont;
    private float artistOverflow;
    private int renderedPage;
    private int renderedArtistOffset;

    internal TextScreen(int width, int height)
    {
        scale = height / 80f;
        margin = 6 * scale;
        textWidth = width - 2 * margin;
        bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        graphics = Graphics.FromImage(bitmap);
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        format = new StringFormat(StringFormat.GenericTypographic);
        format.FormatFlags |= StringFormatFlags.NoWrap;
        headerFont = new Font("Segoe UI", 13 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        titleFont = new Font("Segoe UI", 18 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        wrappedTitleFont = new Font("Segoe UI", 14 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        compactTitleFont = new Font("Segoe UI", 12 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        artistFont = new Font("Segoe UI", 14 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        pixels = new byte[width * height * 2];
    }

    internal void SetTrack(Track value)
    {
        track = value;
        renderedPage = -1;
        titleLines.Clear();
        artistOverflow = 0;
        if (track == null) return;

        layoutFont = titleFont;
        if (Measure(track.Title, titleFont) <= textWidth - 2 * scale)
        {
            titleLines.Add(track.Title);
        }
        else
        {
            layoutFont = wrappedTitleFont;
            titleLines = WrapTitle(track.Title, wrappedTitleFont);
            if (titleLines.Count > 2)
            {
                List<string> compactLines = WrapTitle(track.Title, compactTitleFont);
                if (compactLines.Count <= 2)
                {
                    layoutFont = compactTitleFont;
                    titleLines = compactLines;
                }
            }
        }
        artistOverflow = Math.Max(0, Measure(track.Artist, artistFont) - textWidth + 2 * scale);
    }

    private float Measure(string text, Font font)
    {
        return graphics.MeasureString(text, font, int.MaxValue, format).Width;
    }

    private List<string> WrapTitle(string text, Font font)
    {
        var lines = new List<string>();
        while (text.Length > 0)
        {
            int[] starts = StringInfo.ParseCombiningCharacters(text);
            int fitted = 0;
            int space = 0;
            for (int i = 0; i < starts.Length; i++)
            {
                int end = i + 1 < starts.Length ? starts[i + 1] : text.Length;
                if (Measure(text.Substring(0, end), font) > textWidth - 2 * scale) break;
                if (char.IsWhiteSpace(text, starts[i])) space = starts[i];
                fitted = end;
            }

            int cut = fitted == text.Length || space == 0 ? fitted : space;
            if (cut == 0) cut = StringInfo.GetNextTextElement(text).Length;
            lines.Add(text.Substring(0, cut).TrimEnd());
            text = text.Substring(cut).TrimStart();
        }
        return lines;
    }

    private float ScrollOffset(float overflow, long elapsed)
    {
        const int pause = 1500;
        float speed = 0.025f * scale;
        float travelTime = overflow / speed;
        float phase = elapsed % (2 * (pause + travelTime));
        if (phase < pause + travelTime)
            return Math.Max(0, (phase - pause) * speed);
        return Math.Min(overflow, (2 * (pause + travelTime) - phase) * speed);
    }

    internal unsafe byte[] Render(long elapsed)
    {
        int pageCount = Math.Max(1, (titleLines.Count + 1) / 2);
        int page = (int)(elapsed / 3000 % pageCount);
        int artistOffset = (int)Math.Round(ScrollOffset(artistOverflow, elapsed));
        if (page == renderedPage && artistOffset == renderedArtistOffset) return pixels;

        graphics.ResetClip();
        graphics.Clear(Color.Black);
        if (track != null)
        {
            graphics.SetClip(new RectangleF(margin, 0, textWidth, bitmap.Height));
            graphics.DrawString("Now playing", headerFont, Brushes.White, margin, 8 * scale, format);
            int first = page * 2;
            bool twoLines = titleLines.Count > 1;
            graphics.DrawString(titleLines[first], layoutFont, Brushes.White, margin, (twoLines ? 25 : 28) * scale, format);
            if (first + 1 < titleLines.Count)
                graphics.DrawString(titleLines[first + 1], layoutFont, Brushes.White, margin, 41 * scale, format);
            graphics.DrawString(track.Artist, artistFont, Brushes.White, margin - artistOffset, (twoLines ? 59 : 54) * scale, format);
        }
        graphics.Flush();

        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, bitmap.PixelFormat);
        try
        {
            int index = 0;
            for (int y = 0; y < bitmap.Height; y++)
            {
                byte* row = (byte*)data.Scan0 + y * data.Stride;
                for (int x = 0; x < bitmap.Width; x++)
                {
                    int blue = row[4 * x] >> 3;
                    int green = row[4 * x + 1] >> 2;
                    int red = row[4 * x + 2] >> 3;
                    int rgb565 = (red << 11) | (green << 5) | blue;
                    pixels[index++] = (byte)rgb565;
                    pixels[index++] = (byte)(rgb565 >> 8);
                }
            }
        }
        finally { bitmap.UnlockBits(data); }

        renderedPage = page;
        renderedArtistOffset = artistOffset;
        return pixels;
    }

    public void Dispose()
    {
        graphics.Dispose();
        bitmap.Dispose();
        format.Dispose();
        headerFont.Dispose();
        titleFont.Dispose();
        wrappedTitleFont.Dispose();
        compactTitleFont.Dispose();
        artistFont.Dispose();
    }
}
