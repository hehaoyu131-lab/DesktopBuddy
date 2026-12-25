using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DesktopBuddy
{
    // The only network boundary in the application. No input-listener state is accepted here.
    public static class PhotoService
    {
        public const string DefaultEndpoint = "https://api.openai.com/v1/images/edits";
        public const string DefaultModel = "gpt-image-1";
        public const string CharacterPrompt = "Transform the person in the reference photo into an original cute chibi desktop companion sprite. Preserve recognizable hairstyle, glasses, and clothing. Create a front-facing head-and-short-torso character, oversized head and tiny upper body, soft pastel colors, clean rounded outlines, warm expression. The head occupies approximately 65 percent of the sprite height. Entire hair and torso visible, centered, tight crop with 5 percent transparent padding. Real transparent alpha background, not white or checkerboard. The character will be seated behind a miniature keyboard in an app. IMPORTANT: draw no arms, no hands, no keyboard, no mouse, no desk, no chair, no legs, no text or logos; the application draws and animates separate arms and desktop props. Shoulder attachment points should remain unobscured, left and right at approximately 80 percent of the sprite height. Produce a single coherent illustrated character, not a filtered photo and not a circular avatar.";
        private const int MaxResponseBytes = 24 * 1024 * 1024;

        public static Uri ValidateEndpoint(string value)
        {
            Uri endpoint;
            if (!Uri.TryCreate(value, UriKind.Absolute, out endpoint) || endpoint.Scheme != Uri.UriSchemeHttps ||
                String.IsNullOrWhiteSpace(endpoint.Host) || !String.IsNullOrEmpty(endpoint.UserInfo) ||
                !String.IsNullOrEmpty(endpoint.Fragment) || !String.IsNullOrEmpty(endpoint.Query))
                throw new InvalidOperationException("请填写完整的 HTTPS 图片编辑接口地址；地址不能包含用户名、密码、查询参数或片段。");
            return endpoint;
        }

        public static async Task<Bitmap> GenerateAsync(Uri endpoint, string model, string apiKey, byte[] photoPng, CancellationToken cancellationToken)
        {
            ValidateEndpoint(endpoint == null ? "" : endpoint.AbsoluteUri);
            if (String.IsNullOrWhiteSpace(apiKey)) throw new InvalidOperationException("尚未配置生成服务：请先填写你自己的 API 密钥。也可以离线导入已制作的透明 PNG。");
            if (apiKey.Length > 2048 || apiKey.IndexOfAny(new[] { '\r', '\n' }) >= 0) throw new InvalidOperationException("API 密钥格式无效。");
            if (String.IsNullOrWhiteSpace(model) || model.Length > 120 || model.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                throw new InvalidOperationException("请填写服务支持的图片编辑模型名称。");
            if (photoPng == null || photoPng.Length == 0 || photoPng.Length > 16 * 1024 * 1024)
                throw new InvalidOperationException("请先选择有效照片（处理后的照片需小于 16 MB）。");

            // Redirects are disabled: a confirmed destination must never forward the photo or key elsewhere.
            using (var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            using (var client = new HttpClient(handler))
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (var form = new MultipartFormDataContent())
            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                client.Timeout = Timeout.InfiniteTimeSpan;
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                form.Add(new StringContent(model.Trim()), "model");
                form.Add(new StringContent(CharacterPrompt, Encoding.UTF8), "prompt");
                form.Add(new StringContent("1"), "n");
                form.Add(new StringContent("1024x1024"), "size");
                form.Add(new StringContent("medium"), "quality");
                form.Add(new StringContent("transparent"), "background");
                form.Add(new StringContent("png"), "output_format");
                var photo = new ByteArrayContent(photoPng);
                photo.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                // The generic name avoids sending the original filename or local path.
                form.Add(photo, "image[]", "reference.png");
                request.Content = form;
                try
                {
                    using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode) throw new InvalidOperationException(ExplainStatus((int)response.StatusCode));
                        if (response.Content.Headers.ContentLength > MaxResponseBytes)
                            throw new InvalidOperationException("服务返回的内容过大，已停止接收。请使用 1024 × 1024 PNG 输出。");
                        var media = response.Content.Headers.ContentType;
                        if (media != null && !String.IsNullOrEmpty(media.MediaType) && media.MediaType.IndexOf("json", StringComparison.OrdinalIgnoreCase) < 0)
                            throw new InvalidOperationException("服务返回了非 JSON 内容。请确认这是兼容 OpenAI Images Edits 的接口。");
                        using (var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var memory = new MemoryStream())
                        {
                            var chunk = new byte[81920];
                            while (true)
                            {
                                int read = await source.ReadAsync(chunk, 0, chunk.Length, timeout.Token).ConfigureAwait(false);
                                if (read == 0) break;
                                if (memory.Length + read > MaxResponseBytes) throw new InvalidOperationException("服务返回的内容超过 24 MB，已停止接收。");
                                memory.Write(chunk, 0, read);
                            }
                            timeout.Token.ThrowIfCancellationRequested();
                            var serializer = new JavaScriptSerializer { MaxJsonLength = MaxResponseBytes, RecursionLimit = 32 };
                            Dictionary<string, object> root;
                            try { root = serializer.DeserializeObject(Encoding.UTF8.GetString(memory.ToArray())) as Dictionary<string, object>; }
                            catch (ArgumentException) { throw new InvalidOperationException("服务返回了无法读取的 JSON；未保存任何返回内容。"); }
                            catch (InvalidOperationException) { throw new InvalidOperationException("服务返回了无法读取的 JSON；未保存任何返回内容。"); }
                            object values;
                            var items = root != null && root.TryGetValue("data", out values) ? values as object[] : null;
                            var first = items != null && items.Length > 0 ? items[0] as Dictionary<string, object> : null;
                            object encoded;
                            string base64 = first != null && first.TryGetValue("b64_json", out encoded) ? encoded as string : null;
                            if (String.IsNullOrEmpty(base64)) throw new InvalidOperationException("服务未返回 b64_json 图片。本软件仅接收直接返回的图片，不会访问响应中的下载网址。请确认模型和接口支持 PNG 的 base64 输出。");
                            byte[] bytes;
                            try { bytes = Convert.FromBase64String(base64); }
                            catch (FormatException) { throw new InvalidOperationException("服务返回的图片编码无效；生成未完成。"); }
                            timeout.Token.ThrowIfCancellationRequested();
                            return CharacterImageIO.ReadCharacter(bytes);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    if (cancellationToken.IsCancellationRequested) throw;
                    throw new InvalidOperationException("生成超过 3 分钟，已停止等待。服务可能仍已处理并计费；请查看服务账户后再决定是否重试。");
                }
                catch (HttpRequestException)
                { throw new InvalidOperationException("无法连接生成服务，请检查网络、HTTPS 地址及系统证书。未自动重试；请求若已到达服务，可能仍会计费。"); }
                catch (IOException)
                { throw new InvalidOperationException("接收图片时连接中断，未自动重试。服务可能已生成并计费，请先查看服务账户。"); }
            }
        }

        private static string ExplainStatus(int status)
        {
            string hint = status == 401 || status == 403 ? "请检查密钥、账户权限及模型访问权限。" :
                status == 429 ? "账户额度不足或请求过于频繁，请查看服务的用量及账单。" :
                status >= 300 && status < 400 ? "服务请求了重定向；为确保照片只发送到已确认地址，已拒绝跟随。请填写最终接口地址。" :
                status == 400 || status == 404 ? "请检查接口地址、模型名称，以及服务是否支持透明 PNG 图片编辑。" : "请稍后检查服务状态。";
            return "生成服务返回 HTTP " + status + "。" + hint + "\n没有生成成功的图片，也没有自动重试。";
        }
    }

    public static class CharacterImageIO
    {
        public static byte[] ReadLimitedFile(string path, int maxBytes)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (file.Length < 32 || file.Length > maxBytes) throw new InvalidOperationException("图片为空或过大；素材不超过 12 MB，照片不超过 20 MB。");
                byte[] data = new byte[(int)file.Length];
                int offset = 0;
                while (offset < data.Length)
                {
                    int read = file.Read(data, offset, data.Length - offset);
                    if (read == 0) throw new IOException("图片读取中断。");
                    offset += read;
                }
                return data;
            }
        }

        public static Bitmap ReadCharacter(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 32 || bytes.Length > 12 * 1024 * 1024)
                throw new InvalidOperationException("角色素材必须是小于 12 MB 的透明 PNG。");
            if (bytes[0] != 137 || bytes[1] != 80 || bytes[2] != 78 || bytes[3] != 71 || bytes[4] != 13 || bytes[5] != 10 || bytes[6] != 26 || bytes[7] != 10)
                throw new InvalidOperationException("角色素材必须是透明 PNG；照片请从“照片转 Q 版”入口选择。");
            uint width = BigEndian(bytes, 16), height = BigEndian(bytes, 20);
            if (width < 32 || height < 32 || width > 4096 || height > 4096 || (long)width * height > 12000000)
                throw new InvalidOperationException("素材尺寸需在 32～4096 像素之间，且不超过 1200 万像素。");
            Bitmap result = DecodeAndResize(bytes, 1024, false);
            try { CheckTransparency(result); return result; }
            catch { result.Dispose(); throw; }
        }

        internal static void CheckTransparency(Bitmap result)
        {
            int transparent = 0, visible = 0, sampled = 0;
            int step = Math.Max(1, Math.Min(result.Width, result.Height) / 100);
            for (int y = 0; y < result.Height; y += step)
                for (int x = 0; x < result.Width; x += step)
                {
                    int alpha = result.GetPixel(x, y).A;
                    if (alpha < 240) transparent++;
                    if (alpha > 100) visible++;
                    sampled++;
                }
            if (transparent < sampled / 100 || visible < sampled / 100)
            {
                throw new InvalidOperationException("图片缺少有效的透明背景或人物内容。请使用真正透明的 PNG（不要白底或棋盘格截图）；生成服务若未抠图，可更换服务或先处理素材再导入。");
            }
        }

        public static byte[] PreparePhoto(string path)
        {
            var bytes = ReadLimitedFile(path, 20 * 1024 * 1024);
            using (var bitmap = DecodeAndResize(bytes, 1600, true))
            using (var stream = new MemoryStream())
            {
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        private static uint BigEndian(byte[] data, int i)
        { return ((uint)data[i] << 24) | ((uint)data[i + 1] << 16) | ((uint)data[i + 2] << 8) | data[i + 3]; }

        internal static Bitmap DecodeAndResize(byte[] bytes, int maxEdge, bool allowJpeg)
        {
            try
            {
                using (var stream = new MemoryStream(bytes, false))
                using (var original = Image.FromStream(stream, false, false))
                {
                    if (original.RawFormat.Guid != ImageFormat.Png.Guid && (!allowJpeg || original.RawFormat.Guid != ImageFormat.Jpeg.Guid))
                        throw new InvalidOperationException("请选择 PNG 或 JPEG 图片。");
                    if (original.Width < 32 || original.Height < 32 || original.Width > 8192 || original.Height > 8192 || (long)original.Width * original.Height > 24000000)
                        throw new InvalidOperationException("图片尺寸不受支持：最小 32 像素，最大边长 8192 像素，总像素不超过 2400 万。");
                    if (allowJpeg)
                    {
                        try
                        {
                            var orientation = original.GetPropertyItem(0x0112);
                            int value = orientation.Value[0];
                            RotateFlipType transform = value == 2 ? RotateFlipType.RotateNoneFlipX : value == 3 ? RotateFlipType.Rotate180FlipNone :
                                value == 4 ? RotateFlipType.Rotate180FlipX : value == 5 ? RotateFlipType.Rotate90FlipX : value == 6 ? RotateFlipType.Rotate90FlipNone :
                                value == 7 ? RotateFlipType.Rotate270FlipX : value == 8 ? RotateFlipType.Rotate270FlipNone : RotateFlipType.RotateNoneFlipNone;
                            original.RotateFlip(transform);
                        }
                        catch (ArgumentException) { }
                    }
                    double ratio = Math.Min(1.0, (double)maxEdge / Math.Max(original.Width, original.Height));
                    var result = new Bitmap(Math.Max(1, (int)(original.Width * ratio)), Math.Max(1, (int)(original.Height * ratio)), PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(result))
                    using (var attributes = new ImageAttributes())
                    {
                        g.Clear(Color.Transparent);
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        attributes.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(original, new Rectangle(0, 0, result.Width, result.Height), 0, 0, original.Width, original.Height, GraphicsUnit.Pixel, attributes);
                    }
                    // Drawing into a new bitmap deliberately removes metadata, including GPS/EXIF.
                    return result;
                }
            }
            catch (ArgumentException) { throw new InvalidOperationException("无法读取图片，请选择有效的 PNG 或 JPEG 文件。"); }
            catch (OutOfMemoryException) { throw new InvalidOperationException("图片无法解码或占用内存过大，请换用较小的 PNG / JPEG 文件。"); }
        }
    }
}
