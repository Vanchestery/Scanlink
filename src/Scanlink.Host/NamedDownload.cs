using Microsoft.Net.Http.Headers;

namespace Scanlink.Host;

public static class NamedDownload
{
    public static string Attachment(string fileName)
    {
        // Запасное filename заменяет кириллицу на «_». Браузер тогда выбрасывает настоящие подчёркивания из filename*.
        var header = new ContentDispositionHeaderValue("attachment");
        header.FileNameStar = fileName;
        return header.ToString();
    }

    public static IResult Pdf(Stream body, string fileName) => new Result(body, Attachment(fileName));

    private sealed class Result(Stream body, string disposition) : IResult
    {
        public async Task ExecuteAsync(HttpContext http)
        {
            http.Response.ContentType = "application/pdf";
            http.Response.Headers.ContentDisposition = disposition;
            await using (body)
                await body.CopyToAsync(http.Response.Body, http.RequestAborted);
        }
    }
}
