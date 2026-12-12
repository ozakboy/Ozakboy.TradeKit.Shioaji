using System.Text.Json;
using Ozakboy.TradeKit.Shioaji.Contracts;
using Ozakboy.TradeKit.Shioaji.Orders;

namespace Ozakboy.TradeKit.Shioaji.Streaming;

/// <summary>
/// 把一個 SSE 事件(事件名加 <c>data</c> 原文)對映成型別化的事件。
/// Maps one SSE event, an event name plus the raw <c>data</c>, to a typed event.
/// </summary>
/// <remarks>
/// <para>
/// <b>分類順序。</b>
/// <b>The classification order.</b>
/// </para>
/// <list type="number">
/// <item><description>
/// 事件名是 <c>heartbeat</c> 或 <c>ping</c>(不分大小寫)、或事件名空白 → <see cref="ShioajiHeartbeat"/>。
/// The name is <c>heartbeat</c> or <c>ping</c>, case-insensitively, or blank → <see cref="ShioajiHeartbeat"/>.
/// </description></item>
/// <item><description>
/// <c>data</c> 不是 JSON 物件:事件名是已知的行情 / 委託事件 → 失敗(讀不懂的事件,不能當心跳吞掉);
/// 其他事件名 → <see cref="ShioajiHeartbeat"/>(格式未知的心跳)。
/// <c>data</c> is not a JSON object: a known market or order event name → failure (an unreadable event must not
/// be swallowed as a heartbeat); any other name → <see cref="ShioajiHeartbeat"/> (a heartbeat of unknown format).
/// </description></item>
/// <item><description>
/// 已知事件名 → 型別化事件,必要欄位缺漏 → 失敗。
/// A known name → a typed event, with a failure when a required field is missing.
/// </description></item>
/// <item><description>
/// 其他事件名且 <c>data</c> 是 JSON 物件 → <see cref="ShioajiUnknownEvent"/>。
/// Any other name with a JSON-object <c>data</c> → <see cref="ShioajiUnknownEvent"/>.
/// </description></item>
/// </list>
/// </remarks>
internal static class ShioajiStreamEventParser
{
    public const string TickStk = "tick_stk";
    public const string BidAskStk = "bidask_stk";
    public const string QuoteStk = "quote_stk";
    public const string TickFop = "tick_fop";
    public const string BidAskFop = "bidask_fop";
    public const string QuoteFop = "quote_fop";
    public const string QuoteIdx = "quote_idx";
    public const string OrderEvent = "order_event";

    private const int BookDepth = 5;

    public static Result<ShioajiStreamEvent> Parse(string eventName, string data, DateTimeOffset receivedAt)
    {
        var name = eventName.Trim();

        if (name.Length == 0
            || name.Equals("heartbeat", StringComparison.OrdinalIgnoreCase)
            || name.Equals("ping", StringComparison.OrdinalIgnoreCase))
        {
            return Heartbeat(name, data, receivedAt);
        }

        var known = IsKnown(name);
        JsonDocument? document = null;

        try
        {
            if (!TryParseObject(data, out document))
            {
                return known
                    ? ShioajiErrors.MalformedEvent(name, "data 不是 JSON 物件。The data is not a JSON object.")
                    : Heartbeat(name, data, receivedAt);
            }

            var root = document.RootElement;

            return name switch
            {
                TickStk => Wrap(ReadTickStk(root, receivedAt)),
                BidAskStk => Wrap(ReadBidAskStk(root, receivedAt)),
                QuoteStk => Wrap(ReadQuoteStk(root, receivedAt)),
                TickFop => Wrap(ReadTickFop(root, receivedAt)),
                BidAskFop => Wrap(ReadBidAskFop(root, receivedAt)),
                QuoteFop => Wrap(ReadQuoteFop(root, receivedAt)),
                QuoteIdx => Wrap(ReadQuoteIdx(root, receivedAt)),
                OrderEvent => Wrap(ReadOrderEvent(root, data, receivedAt)),
                _ => new ShioajiUnknownEvent { ReceivedAt = receivedAt, EventName = name, RawData = data },
            };
        }
        finally
        {
            document?.Dispose();
        }
    }

    private static bool IsKnown(string name) =>
        name is TickStk or BidAskStk or QuoteStk or TickFop or BidAskFop or QuoteFop or QuoteIdx or OrderEvent;

    private static Result<ShioajiStreamEvent> Heartbeat(string name, string data, DateTimeOffset receivedAt) =>
        new ShioajiHeartbeat { ReceivedAt = receivedAt, EventName = name, RawData = data };

    private static Result<ShioajiStreamEvent> Wrap<T>(Result<T> result)
        where T : ShioajiStreamEvent =>
        result.IsFailure ? result.ToFailure<ShioajiStreamEvent>() : result.GetValueOrThrow();

    private static bool TryParseObject(string data, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out JsonDocument? document)
    {
        document = null;

        if (string.IsNullOrWhiteSpace(data))
        {
            return false;
        }

        try
        {
            var parsed = JsonDocument.Parse(data);

            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
            {
                parsed.Dispose();
                return false;
            }

            document = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // ---------------------------------------------------------------- 股票
    // ---------------------------------------------------------------- Stocks

    private static Result<ShioajiTickStk> ReadTickStk(JsonElement root, DateTimeOffset receivedAt)
    {
        var f = new ShioajiFieldReader(root, TickStk);
        var code = f.RequiredString("code");
        var time = RequiredTime(f);
        var close = f.RequiredDecimal("close");

        var tick = new ShioajiTickStk
        {
            ReceivedAt = receivedAt,
            Code = code,
            Exchange = f.OptionalString("exchange"),
            Time = time,
            Open = f.OptionalDecimal("open"),
            AvgPrice = f.OptionalDecimal("avg_price"),
            Close = close,
            High = f.OptionalDecimal("high"),
            Low = f.OptionalDecimal("low"),
            Amount = f.OptionalDecimal("amount"),
            TotalAmount = f.OptionalDecimal("total_amount"),
            Volume = f.OptionalDecimal("volume"),
            TotalVolume = f.OptionalDecimal("total_volume"),
            TickType = TickType(f),
            ChgType = ChgType(f),
            PriceChg = f.OptionalDecimal("price_chg"),
            PctChg = f.OptionalDecimal("pct_chg"),
            BidSideTotalVol = f.OptionalDecimal("bid_side_total_vol"),
            AskSideTotalVol = f.OptionalDecimal("ask_side_total_vol"),
            BidSideTotalCnt = f.OptionalInt64("bid_side_total_cnt"),
            AskSideTotalCnt = f.OptionalInt64("ask_side_total_cnt"),
            ClosingOddlotShares = f.OptionalDecimal("closing_oddlot_shares"),
            ClosingOddlotClose = f.OptionalDecimal("closing_oddlot_close"),
            ClosingOddlotAmount = f.OptionalDecimal("closing_oddlot_amount"),
            ClosingOddlotBidPrice = f.OptionalDecimal("closing_oddlot_bid_price"),
            ClosingOddlotAskPrice = f.OptionalDecimal("closing_oddlot_ask_price"),
            FixedTradeVol = f.OptionalDecimal("fixed_trade_vol"),
            FixedTradeAmount = f.OptionalDecimal("fixed_trade_amount"),
            Suspend = f.OptionalBool("suspend") ?? false,
            Simtrade = f.OptionalBool("simtrade") ?? false,
            IntradayOdd = f.OptionalBool("intraday_odd") ?? false,
        };

        return Finish(f, tick);
    }

    private static Result<ShioajiBidAskStk> ReadBidAskStk(JsonElement root, DateTimeOffset receivedAt)
    {
        var f = new ShioajiFieldReader(root, BidAskStk);
        var code = f.RequiredString("code");
        var time = RequiredTime(f);
        var bidPrice = RequiredBook(f, "bid_price");
        var bidVolume = RequiredBook(f, "bid_volume");
        var askPrice = RequiredBook(f, "ask_price");
        var askVolume = RequiredBook(f, "ask_volume");

        var book = new ShioajiBidAskStk
        {
            ReceivedAt = receivedAt,
            Code = code,
            Exchange = f.OptionalString("exchange"),
            Time = time,
            BidPrice = bidPrice,
            BidVolume = bidVolume,
            DiffBidVol = OptionalBook(f, "diff_bid_vol"),
            AskPrice = askPrice,
            AskVolume = askVolume,
            DiffAskVol = OptionalBook(f, "diff_ask_vol"),
            Suspend = f.OptionalBool("suspend") ?? false,
            Simtrade = f.OptionalBool("simtrade") ?? false,
            IntradayOdd = f.OptionalBool("intraday_odd") ?? false,
        };

        return Finish(f, book);
    }

    private static Result<ShioajiQuoteStk> ReadQuoteStk(JsonElement root, DateTimeOffset receivedAt)
    {
        var f = new ShioajiFieldReader(root, QuoteStk);
        var code = f.RequiredString("code");
        var time = RequiredTime(f);
        var close = f.RequiredDecimal("close");
        var bidPrice = RequiredBook(f, "bid_price");
        var bidVolume = RequiredBook(f, "bid_volume");
        var askPrice = RequiredBook(f, "ask_price");
        var askVolume = RequiredBook(f, "ask_volume");

        var quote = new ShioajiQuoteStk
        {
            ReceivedAt = receivedAt,
            Code = code,
            Exchange = f.OptionalString("exchange"),
            Time = time,
            Open = f.OptionalDecimal("open"),
            AvgPrice = f.OptionalDecimal("avg_price"),
            Close = close,
            High = f.OptionalDecimal("high"),
            Low = f.OptionalDecimal("low"),
            Amount = f.OptionalDecimal("amount"),
            TotalAmount = f.OptionalDecimal("total_amount"),
            Volume = f.OptionalDecimal("volume"),
            TotalVolume = f.OptionalDecimal("total_volume"),
            TickType = TickType(f),
            ChgType = ChgType(f),
            PriceChg = f.OptionalDecimal("price_chg"),
            PctChg = f.OptionalDecimal("pct_chg"),
            BidSideTotalVol = f.OptionalDecimal("bid_side_total_vol"),
            AskSideTotalVol = f.OptionalDecimal("ask_side_total_vol"),
            BidSideTotalCnt = f.OptionalInt64("bid_side_total_cnt"),
            AskSideTotalCnt = f.OptionalInt64("ask_side_total_cnt"),
            BidPrice = bidPrice,
            BidVolume = bidVolume,
            DiffBidVol = OptionalBook(f, "diff_bid_vol"),
            AskPrice = askPrice,
            AskVolume = askVolume,
            DiffAskVol = OptionalBook(f, "diff_ask_vol"),
            AvailBorrowing = f.OptionalDecimal("avail_borrowing"),
            Suspend = f.OptionalBool("suspend") ?? false,
            Simtrade = f.OptionalBool("simtrade") ?? false,
        };

        return Finish(f, quote);
    }

    // ---------------------------------------------------------------- 期貨與選擇權
    // ---------------------------------------------------------------- Futures and options

    private static Result<ShioajiTickFop> ReadTickFop(JsonElement root, DateTimeOffset receivedAt)
    {
        var f = new ShioajiFieldReader(root, TickFop);
        var code = f.RequiredString("code");
        var time = RequiredTime(f);
        var close = f.RequiredDecimal("close");

        var tick = new ShioajiTickFop
        {
            ReceivedAt = receivedAt,
            Code = code,
            Exchange = f.OptionalString("exchange"),
            Time = time,
            Open = f.OptionalDecimal("open"),
            UnderlyingPrice = f.OptionalDecimal("underlying_price"),
            BidSideTotalVol = f.OptionalDecimal("bid_side_total_vol"),
            AskSideTotalVol = f.OptionalDecimal("ask_side_total_vol"),
            AvgPrice = f.OptionalDecimal("avg_price"),
            Close = close,
            High = f.OptionalDecimal("high"),
            Low = f.OptionalDecimal("low"),
            Amount = f.OptionalDecimal("amount"),
            TotalAmount = f.OptionalDecimal("total_amount"),
            Volume = f.OptionalDecimal("volume"),
            TotalVolume = f.OptionalDecimal("total_volume"),
            TickType = TickType(f),
            ChgType = ChgType(f),
            PriceChg = f.OptionalDecimal("price_chg"),
            PctChg = f.OptionalDecimal("pct_chg"),
            Simtrade = f.OptionalBool("simtrade") ?? false,
        };

        return Finish(f, tick);
    }

    private static Result<ShioajiBidAskFop> ReadBidAskFop(JsonElement root, DateTimeOffset receivedAt)
    {
        var f = new ShioajiFieldReader(root, BidAskFop);
        var code = f.RequiredString("code");
        var time = RequiredTime(f);
        var bidPrice = RequiredBook(f, "bid_price");
        var bidVolume = RequiredBook(f, "bid_volume");
        var askPrice = RequiredBook(f, "ask_price");
        var askVolume = RequiredBook(f, "ask_volume");

        var book = new ShioajiBidAskFop
        {
            ReceivedAt = receivedAt,
            Code = code,
            Exchange = f.OptionalString("exchange"),
            Time = time,
            BidTotalVol = f.OptionalDecimal("bid_total_vol"),
            AskTotalVol = f.OptionalDecimal("ask_total_vol"),
            BidPrice = bidPrice,
            BidVolume = bidVolume,
            DiffBidVol = OptionalBook(f, "diff_bid_vol"),
            AskPrice = askPrice,
            AskVolume = askVolume,
            DiffAskVol = OptionalBook(f, "diff_ask_vol"),
            FirstDerivedBidPrice = f.OptionalDecimal("first_derived_bid_price"),
            FirstDerivedAskPrice = f.OptionalDecimal("first_derived_ask_price"),
            FirstDerivedBidVol = f.OptionalDecimal("first_derived_bid_vol"),
            FirstDerivedAskVol = f.OptionalDecimal("first_derived_ask_vol"),
            UnderlyingPrice = f.OptionalDecimal("underlying_price"),
            Simtrade = f.OptionalBool("simtrade") ?? false,
        };

        return Finish(f, book);
    }

    private static Result<ShioajiQuoteFop> ReadQuoteFop(JsonElement root, DateTimeOffset receivedAt)
    {
        var f = new ShioajiFieldReader(root, QuoteFop);
        var code = f.RequiredString("code");
        var time = RequiredTime(f);
        var close = f.RequiredDecimal("close");
        var bidPrice = RequiredBook(f, "bid_price");
        var bidVolume = RequiredBook(f, "bid_volume");
        var askPrice = RequiredBook(f, "ask_price");
        var askVolume = RequiredBook(f, "ask_volume");

        var quote = new ShioajiQuoteFop
        {
            ReceivedAt = receivedAt,
            Code = code,
            Exchange = f.OptionalString("exchange"),
            Time = time,
            Open = f.OptionalDecimal("open"),
            Close = close,
            High = f.OptionalDecimal("high"),
            Low = f.OptionalDecimal("low"),
            AvgPrice = f.OptionalDecimal("avg_price"),
            Amount = f.OptionalDecimal("amount"),
            TotalAmount = f.OptionalDecimal("total_amount"),
            Volume = f.OptionalDecimal("volume"),
            TotalVolume = f.OptionalDecimal("total_volume"),
            TickType = TickType(f),
            ChgType = ChgType(f),
            PriceChg = f.OptionalDecimal("price_chg"),
            PctChg = f.OptionalDecimal("pct_chg"),
            UnderlyingPrice = f.OptionalDecimal("underlying_price"),
            BidPrice = bidPrice,
            BidVolume = bidVolume,
            DiffBidVol = OptionalBook(f, "diff_bid_vol"),
            AskPrice = askPrice,
            AskVolume = askVolume,
            DiffAskVol = OptionalBook(f, "diff_ask_vol"),
            Simtrade = f.OptionalBool("simtrade") ?? false,
        };

        return Finish(f, quote);
    }

    private static Result<ShioajiQuoteIdx> ReadQuoteIdx(JsonElement root, DateTimeOffset receivedAt)
    {
        var f = new ShioajiFieldReader(root, QuoteIdx);
        var code = f.RequiredString("code");

        // 實測(shioaji server 1.7.10,模擬環境,2026-11-12 12:17 台北,原文見 Fixtures\quote_idx.json):
        // quote_idx 的欄位名是大寫開頭(Date / Time / Reference / Open / High / Low / Close / AmountSum / Amount /
        // Volume / VolSum …),只有 exchange 與 code 是小寫;Time 是台北牆上時間、只到秒(「12:17:20」);沒有漲跌欄位。
        // 股票與期貨事件全是小寫加底線,所以 0.3.2 以前用同一套名字讀,每一則都缺 datetime;0.3.3 放寬了時間,卻還缺 close。
        // 小寫的名字(0.1.0 的推定,與 Python SDK QuoteIdxV1 的名字)留在後面當備援。
        // Measured (shioaji server 1.7.10, simulation, 12:17 Taipei on 2026-11-12; raw text in Fixtures\quote_idx.json):
        // quote_idx names its fields in PascalCase (Date, Time, Reference, Open, High, Low, Close, AmountSum, Amount,
        // Volume, VolSum …) with only exchange and code in lower case; Time is Taipei wall-clock time to the second
        // ("12:17:20"); there are no change fields. Stock and futures events are all snake_case, so up to 0.3.2 the
        // same names were used here and every event lacked datetime; 0.3.3 relaxed the time and then lacked close.
        // The lower-case names (the 0.1.0 guess and the Python SDK's QuoteIdxV1) stay as a fallback.
        //
        // 指數約每 5 秒一筆、不能下單:時間讀不懂時用接收時刻並標記,不把整則事件丟掉。
        // An index updates about every 5 seconds and cannot be traded, so an unreadable time becomes the arrival
        // time, flagged, instead of dropping the whole event.
        var timeRead = ShioajiTimestamps.TryFromDateAndTime(f.OptionalString("Date"), f.OptionalString("Time"), out var time)
            || TryReadTime(f, out time);
        var close = f.OptionalDecimal("Close") ?? f.OptionalDecimal("close");

        if (close is null)
        {
            f.Fail("Close");
        }

        var quote = new ShioajiQuoteIdx
        {
            ReceivedAt = receivedAt,
            Code = code,
            Exchange = f.OptionalString("exchange"),
            Time = timeRead ? time : receivedAt,
            TimeIsReceivedAt = !timeRead,
            Reference = f.OptionalDecimal("Reference") ?? f.OptionalDecimal("reference"),
            Open = f.OptionalDecimal("Open") ?? f.OptionalDecimal("open"),
            High = f.OptionalDecimal("High") ?? f.OptionalDecimal("high"),
            Low = f.OptionalDecimal("Low") ?? f.OptionalDecimal("low"),
            Close = close ?? 0m,
            Amount = f.OptionalDecimal("Amount") ?? f.OptionalDecimal("amount"),
            TotalAmount = f.OptionalDecimal("AmountSum") ?? f.OptionalDecimal("total_amount") ?? f.OptionalDecimal("amount_sum"),
            Volume = f.OptionalDecimal("Volume") ?? f.OptionalDecimal("volume"),
            TotalVolume = f.OptionalDecimal("VolSum") ?? f.OptionalDecimal("total_volume") ?? f.OptionalDecimal("vol_sum"),
            PriceChg = f.OptionalDecimal("price_chg"),
            PctChg = f.OptionalDecimal("pct_chg"),
        };

        return Finish(f, quote);
    }

    // ---------------------------------------------------------------- 委託回報
    // ---------------------------------------------------------------- Order reports

    private static Result<ShioajiOrderEvent> ReadOrderEvent(JsonElement root, string rawJson, DateTimeOffset receivedAt)
    {
        var (body, state) = UnwrapOrderEvent(root);
        var f = new ShioajiFieldReader(body, OrderEvent);

        // event_id 是去重用的鍵,但官方型別註記允許空字串(沒有識別碼的紀錄為 ""),server 也把非字串值正規化成 "";
        // 缺漏時給空字串、照常送出,不自己編識別碼,去重的替代鍵由呼叫端決定(RawJson 完整保留)。
        // event_id is the de-duplication key, but the official type note allows an empty string (records without an
        // ID) and the server normalises non-string values to "". A missing value becomes "" and the event is still
        // delivered; no identifier is invented here, and the caller picks a substitute key (RawJson is kept in full).
        var eventId = f.OptionalString("event_id")?.Trim() ?? string.Empty;

        ShioajiOrderEventDeal? deal = null;
        var isDeal = false;

        if (f.TryGet("deal", out var dealElement) && dealElement.ValueKind == JsonValueKind.Object)
        {
            deal = ReadDeal(dealElement);
            isDeal = true;
        }
        else if (f.TryGet("trade_id", out _) && f.TryGet("exchange_seq", out _))
        {
            deal = ReadDeal(body);
            isDeal = true;
        }

        var explicitType = f.OptionalString("event_type") ?? state;
        var type = explicitType is not null
            ? ParseEventType(explicitType)
            : (isDeal ? ShioajiOrderEventType.Deal : ShioajiOrderEventType.Order);

        ShioajiOrder? order = null;

        if (f.TryGet("order", out var orderElement))
        {
            var parsedOrder = ShioajiTradeParser.ParseOrder(orderElement, OrderEvent);
            order = parsedOrder.IsSuccess ? parsedOrder.GetValueOrThrow() : null;
        }

        ShioajiContract? contract = null;

        if (f.TryGet("contract", out var contractElement))
        {
            var parsedContract = ShioajiContractParser.ParseContract(contractElement, OrderEvent);
            contract = parsedContract.IsSuccess ? parsedContract.GetValueOrThrow() : null;
        }

        return new ShioajiOrderEvent
        {
            ReceivedAt = receivedAt,
            EventId = eventId,
            EventType = type,
            Operation = ReadOperation(f),
            Order = order,
            Status = ReadEventStatus(f),
            Deal = deal,
            Contract = contract,
            RawJson = rawJson,
        };
    }

    /// <summary>
    /// 拆開真 server 的回報包裝。2026-11-02 盤中模擬實測的外形是
    /// <c>{"state":"StockOrder","data":{"StockOrder":{event_id, operation, order, status, contract}}}</c>:
    /// <c>data</c> 是以種類為鍵的物件(外部標記的列舉,種類有 StockOrder / StockDeal / FuturesOrder / FuturesDeal),
    /// <c>state</c> 重複一次種類。沒有 <c>data</c> 物件的扁平外形(文件上的欄位清單)原樣讀。
    /// Unwraps the real server's report envelope. The shape measured in the simulation during the session on
    /// 2026-11-02 is <c>{"state":"StockOrder","data":{"StockOrder":{...}}}</c>: <c>data</c> is keyed by the kind (an
    /// externally tagged enum: StockOrder / StockDeal / FuturesOrder / FuturesDeal) and <c>state</c> repeats the kind.
    /// A flat shape without a <c>data</c> object (the documentation's field list) is read as is.
    /// </summary>
    /// <returns>回報本體與種類名稱(沒有包裝時為 <see langword="null"/>)。The report body and the kind name (null without an envelope).</returns>
    private static (JsonElement Body, string? State) UnwrapOrderEvent(JsonElement root)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return (root, null);
        }

        var state = root.TryGetProperty("state", out var stateElement) && stateElement.ValueKind == JsonValueKind.String
            ? stateElement.GetString()
            : null;

        if (!string.IsNullOrWhiteSpace(state) && data.TryGetProperty(state, out var tagged) && tagged.ValueKind == JsonValueKind.Object)
        {
            return (tagged, state);
        }

        // state 缺漏或對不上:data 只有一個物件屬性時,屬性名就是種類。
        // state missing or mismatched: when data holds a single object property, its name is the kind.
        JsonProperty? only = null;
        var count = 0;

        foreach (var property in data.EnumerateObject())
        {
            count++;
            only = property;
        }

        if (count == 1 && only!.Value.Value.ValueKind == JsonValueKind.Object)
        {
            return (only.Value.Value, string.IsNullOrWhiteSpace(state) ? only.Value.Name : state);
        }

        return (data, string.IsNullOrWhiteSpace(state) ? null : state);
    }

    private static ShioajiOrderEventType ParseEventType(string text)
    {
        var lowered = text.Trim().ToUpperInvariant();

        if (lowered.Contains("DEAL", StringComparison.Ordinal))
        {
            return ShioajiOrderEventType.Deal;
        }

        return lowered.Contains("ORDER", StringComparison.Ordinal) ? ShioajiOrderEventType.Order : ShioajiOrderEventType.Unknown;
    }

    private static ShioajiOrderOperation? ReadOperation(ShioajiFieldReader f)
    {
        if (!f.TryGet("operation", out var element) || element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var o = new ShioajiFieldReader(element, "order_event.operation");

        return new ShioajiOrderOperation
        {
            OpType = o.OptionalString("op_type"),
            OpCode = o.OptionalString("op_code"),
            OpMsg = o.OptionalString("op_msg"),
        };
    }

    private static ShioajiOrderEventStatus? ReadEventStatus(ShioajiFieldReader f)
    {
        if (!f.TryGet("status", out var element) || element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var s = new ShioajiFieldReader(element, "order_event.status");
        DateTimeOffset? exchangeTs = null;

        if (s.TryGet("exchange_ts", out var ts) && ShioajiTimestamps.TryRead(ts, out var read))
        {
            exchangeTs = read;
        }

        return new ShioajiOrderEventStatus
        {
            Id = s.OptionalString("id"),
            ExchangeTs = exchangeTs,
            ModifiedPrice = s.OptionalDecimal("modified_price"),
            CancelQuantity = s.OptionalDecimal("cancel_quantity"),
            OrderQuantity = s.OptionalDecimal("order_quantity"),
            WebId = s.OptionalString("web_id"),
        };
    }

    private static ShioajiOrderEventDeal? ReadDeal(JsonElement element)
    {
        var d = new ShioajiFieldReader(element, "order_event.deal");
        var price = d.OptionalDecimal("price");
        var quantity = d.OptionalDecimal("quantity");

        // 成交沒有價或量就不是成交:回 null,讓 Order / Status 照常送出,RawJson 仍可看到原文。
        // A fill without a price or quantity is not a fill: null, so Order and Status are still delivered and the
        // original text is still in RawJson.
        if (price is null || quantity is null)
        {
            return null;
        }

        DateTimeOffset? ts = null;

        if (d.TryGet("ts", out var stamp) && ShioajiTimestamps.TryRead(stamp, out var read))
        {
            ts = read;
        }

        return new ShioajiOrderEventDeal
        {
            TradeId = d.OptionalString("trade_id"),
            Seqno = d.OptionalString("seqno"),
            Ordno = d.OptionalString("ordno"),
            ExchangeSeq = d.OptionalString("exchange_seq"),
            BrokerId = d.OptionalString("broker_id"),
            AccountId = d.OptionalString("account_id"),
            Action = ShioajiWire.Action.Parse(d.OptionalString("action")),
            Code = d.OptionalString("code"),
            OrderCondition = ShioajiWire.OrderCondition.Parse(d.OptionalString("order_cond")),
            OrderLot = ShioajiWire.OrderLot.Parse(d.OptionalString("order_lot")),
            Price = price.Value,
            Quantity = quantity.Value,
            WebId = d.OptionalString("web_id"),
            CustomField = d.OptionalString("custom_field"),
            Ts = ts,
        };
    }

    // ---------------------------------------------------------------- 共用
    // ---------------------------------------------------------------- Shared

    private static Result<T> Finish<T>(ShioajiFieldReader fields, T value)
        where T : ShioajiStreamEvent =>
        fields.IsValid ? value : fields.Error!;

    private static DateTimeOffset RequiredTime(ShioajiFieldReader f)
    {
        if (TryReadTime(f, out var utc))
        {
            return utc;
        }

        f.Fail("datetime");
        return default;
    }

    /// <summary>
    /// 讀事件時間:先 <c>date</c> + <c>time</c>,再 <c>datetime</c>;都讀不懂時回 <see langword="false"/>,不記失敗。
    /// Reads the event time: <c>date</c> + <c>time</c> first, then <c>datetime</c>; <see langword="false"/> when
    /// neither can be read, without recording a failure.
    /// </summary>
    private static bool TryReadTime(ShioajiFieldReader f, out DateTimeOffset utc)
    {
        if (ShioajiTimestamps.TryFromDateAndTime(f.OptionalString("date"), f.OptionalString("time"), out utc))
        {
            return true;
        }

        return f.TryGet("datetime", out var element) && ShioajiTimestamps.TryRead(element, out utc);
    }

    private static ShioajiTickType TickType(ShioajiFieldReader f) =>
        f.OptionalInt64("tick_type") switch
        {
            1 => ShioajiTickType.Outside,
            2 => ShioajiTickType.Inside,
            _ => ShioajiTickType.Undetermined,
        };

    private static ShioajiChangeType ChgType(ShioajiFieldReader f) =>
        f.OptionalInt64("chg_type") switch
        {
            1 => ShioajiChangeType.LimitUp,
            2 => ShioajiChangeType.Up,
            3 => ShioajiChangeType.Flat,
            4 => ShioajiChangeType.Down,
            5 => ShioajiChangeType.LimitDown,
            _ => ShioajiChangeType.Unknown,
        };

    /// <summary>
    /// 讀五檔陣列:必須是長度剛好 5 的數字陣列。長度不對代表 server 的格式與預期不同,
    /// 寧可讓這一則事件失敗,也不要把殘缺的五檔送給策略。
    /// Reads a book array: it must be an array of numbers exactly 5 long. Any other length means the server's format
    /// differs from what is expected, and failing this one event beats handing a strategy a broken book.
    /// </summary>
    private static List<decimal> RequiredBook(ShioajiFieldReader f, string name)
    {
        if (TryReadBook(f, name, out var book))
        {
            return book;
        }

        f.Fail(name);
        return [];
    }

    private static List<decimal>? OptionalBook(ShioajiFieldReader f, string name) =>
        TryReadBook(f, name, out var book) ? book : null;

    private static bool TryReadBook(ShioajiFieldReader f, string name, out List<decimal> book)
    {
        book = [];

        if (!f.TryGet(name, out var element) || element.ValueKind != JsonValueKind.Array || element.GetArrayLength() != BookDepth)
        {
            return false;
        }

        foreach (var item in element.EnumerateArray())
        {
            if (!ShioajiFieldReader.TryReadDecimal(item, out var number))
            {
                book = [];
                return false;
            }

            book.Add(number);
        }

        return true;
    }
}
