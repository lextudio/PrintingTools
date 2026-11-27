using System.Net;
using System.Net.Sockets;
using PrintingTools.Cups.Ipp;

namespace PrintingTools.Cups.Tests;

/// <summary>An in-process HTTP listener that answers the IPP operations the adapter uses.</summary>
internal sealed class FakeCupsServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private int _jobPolls;
    private readonly int _jobState;
    private readonly ushort _failOperation;
    private readonly ushort _hangOperation;

    public FakeCupsServer(string[]? documentFormats = null, int unsupportedAttributeOnValidate = 0, int jobState = 0, ushort failOperation = 0, ushort hangOperation = 0)
    {
        _hangOperation = hangOperation;
        _jobState = jobState;
        _failOperation = failOperation;
        DocumentFormats = documentFormats ?? new[] { "application/pdf" };
        UnsupportedOnValidate = unsupportedAttributeOnValidate != 0;
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Endpoint = new Uri($"http://127.0.0.1:{port}/");
        _listener.Prefixes.Add(Endpoint.ToString());
        _listener.Start();
        _loop = Task.Run(LoopAsync);
    }

    public Uri Endpoint { get; }

    public string[] DocumentFormats { get; }

    public bool UnsupportedOnValidate { get; }

    public List<(ushort Operation, string Path, IppMessage Message)> Requests { get; } = new();

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch
            {
                return;
            }

            try
            {
                using var ms = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(ms).ConfigureAwait(false);
                var request = IppCodec.Decode(ms.ToArray());
                lock (Requests)
                {
                    Requests.Add((request.Code, context.Request.Url!.AbsolutePath, request));
                }

                if (_hangOperation != 0 && request.Code == _hangOperation)
                {
                    await Task.Delay(1500).ConfigureAwait(false);
                }

                var response = Respond(request, context.Request.Url!.AbsolutePath);
                var bytes = IppCodec.Encode(response);
                context.Response.ContentType = "application/ipp";
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            }
            finally
            {
                context.Response.Close();
            }
        }
    }

    private IppMessage Respond(IppMessage request, string path)
    {
        var response = new IppMessage { Code = 0x0000, RequestId = request.RequestId };
        var operation = new IppAttributeGroup(IppTag.OperationAttributes);
        operation.Attributes.Add(new IppAttribute("attributes-charset", IppTag.Charset, IppValue.FromString("utf-8", IppTag.Charset)));
        response.Groups.Add(operation);

        if (_failOperation != 0 && request.Code == _failOperation)
        {
            return new IppMessage { Code = 0x0400, RequestId = request.RequestId, Groups = { operation } };
        }

        switch ((IppOperation)request.Code)
        {
            case IppOperation.CupsGetDefault:
                response.Groups.Add(Printer("printer-name"));
                break;
            case IppOperation.CupsGetPrinters:
                response.Groups.Add(Printer("printer-name", "printer-info", "printer-location", "device-uri", "printer-state", "printer-is-accepting-jobs"));
                break;
            case IppOperation.GetPrinterAttributes when path.EndsWith("/printers/missing"):
                return new IppMessage { Code = 0x0406, RequestId = request.RequestId, Groups = { operation } };
            case IppOperation.GetPrinterAttributes:
                response.Groups.Add(Printer(
                    "media-supported", "media-default", "sides-supported", "print-color-mode-supported", "print-color-mode-default",
                    "copies-supported", "orientation-requested-supported", "document-format-supported", "printer-state", "printer-is-accepting-jobs"));
                break;
            case IppOperation.ValidateJob:
                if (UnsupportedOnValidate)
                {
                    var unsupported = new IppAttributeGroup(IppTag.UnsupportedAttributes);
                    unsupported.Attributes.Add(new IppAttribute("sides", IppTag.Keyword, IppValue.FromString("two-sided-long-edge", IppTag.Keyword)));
                    response.Groups.Add(unsupported);
                }

                break;
            case IppOperation.PrintJob:
                var job = new IppAttributeGroup(IppTag.JobAttributes);
                job.Attributes.Add(new IppAttribute("job-id", IppTag.Integer, IppValue.FromInteger(7)));
                response.Groups.Add(job);
                break;
            case IppOperation.GetJobAttributes:
                var requestedJobId = request.Groups[0].Find("job-id")?.First.AsInt32() ?? 0;
                if (requestedJobId is 404 or 410)
                {
                    return new IppMessage { Code = requestedJobId == 404 ? (ushort)0x0406 : (ushort)0x0407, RequestId = request.RequestId, Groups = { operation } };
                }

                if (requestedJobId == 405)
                {
                    break; // success, but no JobAttributes group
                }

                var state = _jobState != 0 ? _jobState : Interlocked.Increment(ref _jobPolls) < 2 ? 5 : 9; // processing, then completed
                response.Groups.Add(requestedJobId switch
                {
                    8 => Job(8, "Sheets", state, null, null, 5, 3),
                    406 => Job(406, "Mixed", state, null, 7, 5, 3),
                    407 => Job(407, "Reasons", state, 10, 7, 5, 3, new[] { "job-printing", "none" }),
                    408 => Job(408, "SheetOnlyCompleted", state, null, null, null, 3),
                    _ => Job(requestedJobId == 0 ? 7 : requestedJobId, "Report", state, 10, 7, 5, 3),
                });
                break;
            case IppOperation.GetJobs:
                response.Groups.Add(Job(7, "Report", 5, 10, 7, 5, 3));
                response.Groups.Add(Job(9, "Invoice", 9, 2, 2, 2, 2));
                break;
            case IppOperation.CancelJob:
                // CUPS only lets the job's owner cancel it; Print-Job used Environment.UserName.
                if (!string.Equals(request.Groups[0].GetString("requesting-user-name"), Environment.UserName, StringComparison.Ordinal))
                {
                    return new IppMessage { Code = 0x0403, RequestId = request.RequestId, Groups = { operation } };
                }

                break;
            default:
                return new IppMessage { Code = 0x0501, RequestId = request.RequestId, Groups = { operation } };
        }

        return response;
    }

    private static IppAttributeGroup Job(int id, string name, int state, int? impressions, int? impressionsCompleted, int? sheets, int? sheetsCompleted, string[]? reasons = null)
    {
        var group = new IppAttributeGroup(IppTag.JobAttributes);
        group.Attributes.Add(new IppAttribute("job-id", IppTag.Integer, IppValue.FromInteger(id)));
        group.Attributes.Add(new IppAttribute("job-name", IppTag.NameWithoutLanguage, IppValue.FromString(name, IppTag.NameWithoutLanguage)));
        group.Attributes.Add(new IppAttribute("job-state", IppTag.Enum, IppValue.FromInteger(state, IppTag.Enum)));
        if (impressions is { } i)
        {
            group.Attributes.Add(new IppAttribute("job-impressions", IppTag.Integer, IppValue.FromInteger(i)));
        }

        if (impressionsCompleted is { } c)
        {
            group.Attributes.Add(new IppAttribute("job-impressions-completed", IppTag.Integer, IppValue.FromInteger(c)));
        }

        if (sheets is { } s)
        {
            group.Attributes.Add(new IppAttribute("job-media-sheets", IppTag.Integer, IppValue.FromInteger(s)));
        }

        if (sheetsCompleted is { } sc)
        {
            group.Attributes.Add(new IppAttribute("job-media-sheets-completed", IppTag.Integer, IppValue.FromInteger(sc)));
        }

        if (reasons is { Length: > 0 })
        {
            group.Attributes.Add(new IppAttribute("job-state-reasons", IppTag.Keyword,
                reasons.Select(r => IppValue.FromString(r, IppTag.Keyword)).ToArray()));
        }

        group.Attributes.Add(new IppAttribute("job-printer-queue-position", IppTag.Integer, IppValue.FromInteger(id)));
        group.Attributes.Add(new IppAttribute("time-at-creation", IppTag.Integer, IppValue.FromInteger(1_764_240_000)));
        return group;
    }

    private IppAttributeGroup Printer(params string[] only)
    {
        IppAttribute S(string name, IppTag tag, params string[] values) =>
            new(name, tag, values.Select(v => IppValue.FromString(v, tag)).ToArray());

        var all = new List<IppAttribute>
        {
            S("printer-name", IppTag.NameWithoutLanguage, "office"),
            S("printer-info", IppTag.TextWithoutLanguage, "Office Laser"),
            S("printer-location", IppTag.TextWithoutLanguage, "2nd floor"),
            S("device-uri", IppTag.Uri, "usb://Vendor/Model"),
            new("printer-state", IppTag.Enum, IppValue.FromInteger(3, IppTag.Enum)),
            new("printer-is-accepting-jobs", IppTag.Boolean, IppValue.FromBoolean(true)),
            S("media-supported", IppTag.Keyword, "na_letter_8.5x11in", "iso_a4_210x297mm"),
            S("media-default", IppTag.Keyword, "na_letter_8.5x11in"),
            S("sides-supported", IppTag.Keyword, "one-sided", "two-sided-long-edge"),
            S("print-color-mode-supported", IppTag.Keyword, "color", "monochrome"),
            S("print-color-mode-default", IppTag.Keyword, "color"),
            new("copies-supported", IppTag.RangeOfInteger, new IppValue(IppTag.RangeOfInteger, new byte[] { 0, 0, 0, 1, 0, 0, 0, 99 })),
            new("orientation-requested-supported", IppTag.Enum, IppValue.FromInteger(3, IppTag.Enum), IppValue.FromInteger(4, IppTag.Enum)),
            S("document-format-supported", IppTag.MimeMediaType, DocumentFormats),
        };

        var group = new IppAttributeGroup(IppTag.PrinterAttributes);
        group.Attributes.AddRange(all.Where(a => only.Contains(a.Name)));
        return group;
    }

    public IReadOnlyList<ushort> Operations()
    {
        lock (Requests)
        {
            return Requests.Select(r => r.Operation).ToList();
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Close();
        try
        {
            _loop.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // shutting down
        }
    }
}
