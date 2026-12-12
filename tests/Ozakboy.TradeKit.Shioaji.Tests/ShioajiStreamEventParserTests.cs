using Ozakboy.TradeKit.Shioaji.Orders;
using Ozakboy.TradeKit.Shioaji.Streaming;
using Ozakboy.TradeKit.Shioaji.Tests.Support;

namespace Ozakboy.TradeKit.Shioaji.Tests;

[TestClass]
public sealed class ShioajiStreamEventParserTests
{
    private static readonly DateTimeOffset Received = new(2026, 10, 30, 1, 2, 3, TimeSpan.Zero);

    private static string Levels(IEnumerable<decimal> values) =>
        string.Join(',', values.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    private static Result<ShioajiStreamEvent> Parse(string name, string data) =>
        ShioajiStreamEventParser.Parse(name, data, Received);

    [TestMethod]
    public void TickStk_MapsEveryField_AndConvertsTaipeiTimeToUtc()
    {
        var tick = (ShioajiTickStk)TestEvents.Parse("tick_stk", "tick_stk.json");

        Assert.AreEqual("2330", tick.Code);
        Assert.AreEqual("TSE", tick.Exchange);
        Assert.AreEqual(new DateTimeOffset(2026, 10, 30, 1, 0, 1, TimeSpan.Zero).AddTicks(2_345_670), tick.Time);
        Assert.AreEqual(1000.5m, tick.Open);
        Assert.AreEqual(1001.25m, tick.AvgPrice);
        Assert.AreEqual(1002m, tick.Close);
        Assert.AreEqual(1005m, tick.High);
        Assert.AreEqual(998.5m, tick.Low);
        Assert.AreEqual(2m, tick.Volume);
        Assert.AreEqual(2000m, tick.TotalVolume);
        Assert.AreEqual(2_004_000_000m, tick.TotalAmount, "a string-typed number must be readable");
        Assert.AreEqual(ShioajiTickType.Outside, tick.TickType);
        Assert.AreEqual(ShioajiChangeType.Up, tick.ChgType);
        Assert.AreEqual(1.5m, tick.PriceChg);
        Assert.AreEqual(0.15m, tick.PctChg);
        Assert.AreEqual(410L, tick.BidSideTotalCnt);
        Assert.IsFalse(tick.Suspend);
        Assert.IsFalse(tick.Simtrade);
        Assert.IsFalse(tick.IntradayOdd);
        Assert.AreEqual(DateTimeOffset.UnixEpoch, tick.ReceivedAt);
    }

    [TestMethod]
    public void Prices_AreParsedFromTheRawTextAndNeverThroughDouble()
    {
        // 29.8 經過 double 會變成 29.800000000000000710542735760100185871124267578125,轉回 decimal 可能差一個最小單位。
        // Through a double, 29.8 becomes 29.8000000000000007105...; converting back to decimal can be off by one unit.
        var quote = (ShioajiQuoteStk)TestEvents.Parse("quote_stk", "quote_stk.json");

        Assert.AreEqual(29.8m, quote.Close);
        Assert.AreEqual("29.8", quote.Close.ToString(System.Globalization.CultureInfo.InvariantCulture));

        const string highPrecision = """{"code":"X","date":"2026-10-30","time":"09:00:00","close":0.1234567890123456789012345}""";
        var tick = (ShioajiTickStk)Parse("tick_stk", highPrecision).GetValueOrThrow();

        Assert.AreEqual(0.1234567890123456789012345m, tick.Close);
    }

    [TestMethod]
    public void BidAskStk_HasFiveLevelsOnEachSide()
    {
        var book = (ShioajiBidAskStk)TestEvents.Parse("bidask_stk", "bidask_stk.json");

        Assert.AreEqual("1001.5,1001,1000.5,1000,999.5", Levels(book.BidPrice));
        Assert.AreEqual("10,20,30,40,50", Levels(book.BidVolume));
        Assert.AreEqual("1,0,-2,0,3", Levels(book.DiffBidVol!));
        Assert.AreEqual("1002,1002.5,1003,1003.5,1004", Levels(book.AskPrice));
        Assert.AreEqual("5,15,25,35,45", Levels(book.AskVolume));
        Assert.HasCount(5, book.DiffAskVol!);
    }

    [TestMethod]
    public void QuoteStk_CarriesTradeAndBook_AndTheTrialMatchFlag()
    {
        var quote = (ShioajiQuoteStk)TestEvents.Parse("quote_stk", "quote_stk.json");

        Assert.AreEqual(ShioajiTickType.Inside, quote.TickType);
        Assert.AreEqual(ShioajiChangeType.Down, quote.ChgType);
        Assert.AreEqual(-0.5m, quote.PriceChg);
        Assert.HasCount(5, quote.BidPrice);
        Assert.HasCount(5, quote.AskVolume);
        Assert.AreEqual(1234m, quote.AvailBorrowing);
        Assert.IsTrue(quote.Simtrade);
    }

    [TestMethod]
    public void TickFop_BidAskFop_QuoteFop_AndQuoteIdx_Map()
    {
        var tick = (ShioajiTickFop)TestEvents.Parse("tick_fop", "tick_fop.json");
        Assert.AreEqual("TXFK6", tick.Code);
        Assert.AreEqual(23002m, tick.Close);
        Assert.AreEqual(22990.25m, tick.UnderlyingPrice);
        Assert.AreEqual(new DateTimeOffset(2026, 10, 30, 0, 45, 0, TimeSpan.Zero).AddTicks(1_000_000), tick.Time);

        var book = (ShioajiBidAskFop)TestEvents.Parse("bidask_fop", "bidask_fop.json");
        Assert.AreEqual(77m, book.BidTotalVol);
        Assert.AreEqual(23000.5m, book.FirstDerivedBidPrice);
        Assert.AreEqual(2m, book.FirstDerivedAskVol);
        Assert.HasCount(5, book.AskPrice);

        var quote = (ShioajiQuoteFop)TestEvents.Parse("quote_fop", "quote_fop.json");
        Assert.AreEqual(ShioajiChangeType.Flat, quote.ChgType);
        Assert.HasCount(5, quote.BidVolume);

        var index = (ShioajiQuoteIdx)TestEvents.Parse("quote_idx", "quote_idx.json");
        Assert.AreEqual("IX0001", index.Code);
        Assert.AreEqual(43879m, index.Close);
        Assert.IsNull(index.PctChg, "a real quote_idx carries no change fields");
    }

    [TestMethod]
    public void MeasuredStockAndFuturesSamples_Map()
    {
        // 2026-11-12 12:17(台北)對真 server(1.7.10,模擬環境)錄到的原文,見 Fixtures\PROVENANCE.md。
        // 這四種事件都沒有 exchange 欄位;價格與金額是字串型數字,量是數字。
        // Raw text recorded from a real server (1.7.10, simulation) at 12:17 Taipei on 2026-11-12; see
        // Fixtures\PROVENANCE.md. None of the four carries an exchange field; prices and amounts are string-typed
        // numbers and volumes are numbers.
        var tick = (ShioajiTickStk)TestEvents.Parse("tick_stk", "tick_stk_measured.json");
        Assert.AreEqual("1301", tick.Code);
        Assert.IsNull(tick.Exchange);
        Assert.AreEqual(new DateTimeOffset(2026, 11, 12, 4, 17, 17, TimeSpan.Zero).AddTicks(601_780), tick.Time);
        Assert.AreEqual(69.7m, tick.Close);
        Assert.AreEqual(1_590_833_300m, tick.TotalAmount);
        Assert.AreEqual(22328m, tick.TotalVolume);
        Assert.AreEqual(ShioajiTickType.Inside, tick.TickType);
        Assert.AreEqual(ShioajiChangeType.Down, tick.ChgType);
        Assert.AreEqual(-0.5m, tick.PriceChg);
        Assert.AreEqual(2511L, tick.AskSideTotalCnt);
        Assert.IsNull(tick.ClosingOddlotClose, "a JSON null reads as no value, not as zero");
        Assert.AreEqual(0m, tick.FixedTradeAmount);

        var book = (ShioajiBidAskStk)TestEvents.Parse("bidask_stk", "bidask_stk_measured.json");
        Assert.AreEqual("2454", book.Code);
        Assert.AreEqual(3975m, book.BidPrice[0]);
        Assert.AreEqual(156m, book.AskVolume[4]);
        Assert.AreEqual(2m, book.DiffAskVol![4]);

        var futuresTick = (ShioajiTickFop)TestEvents.Parse("tick_fop", "tick_fop_measured.json");
        Assert.AreEqual("TMFK6", futuresTick.Code);
        Assert.AreEqual(new DateTimeOffset(2026, 11, 12, 4, 17, 16, 961, TimeSpan.Zero), futuresTick.Time);
        Assert.AreEqual(44007m, futuresTick.Close);
        Assert.AreEqual(43920.04m, futuresTick.UnderlyingPrice);
        Assert.AreEqual(213917m, futuresTick.TotalVolume);
        Assert.AreEqual(-129m, futuresTick.PriceChg);
        Assert.AreEqual(-0.292278m, futuresTick.PctChg);

        var futuresBook = (ShioajiBidAskFop)TestEvents.Parse("bidask_fop", "bidask_fop_measured.json");
        Assert.AreEqual(17m, futuresBook.BidTotalVol);
        Assert.AreEqual(44011m, futuresBook.AskPrice[0]);
        Assert.AreEqual(-2m, futuresBook.DiffBidVol![0]);
        Assert.AreEqual(0m, futuresBook.FirstDerivedBidPrice);
        Assert.AreEqual(43920.04m, futuresBook.UnderlyingPrice);
    }

    [TestMethod]
    public void OrderEvent_Order_MapsOperationOrderAndStatus()
    {
        var evt = (ShioajiOrderEvent)TestEvents.Parse("order_event", "order_event_order.json");

        Assert.AreEqual("evt-0001", evt.EventId);
        Assert.AreEqual(ShioajiOrderEventType.Order, evt.EventType);
        Assert.AreEqual("New", evt.Operation!.OpType);
        Assert.AreEqual("00", evt.Operation.OpCode);
        Assert.AreEqual("a1b2c3d4", evt.Order!.Id);
        Assert.AreEqual(ShioajiAction.Buy, evt.Order.Action);
        Assert.AreEqual(600.5m, evt.Order.Price);
        Assert.AreEqual(ShioajiOrderCondition.Cash, evt.Order.OrderCondition);
        Assert.AreEqual("sig001", evt.Order.CustomField);
        Assert.AreEqual("9A95", evt.Order.Account!.BrokerId);
        Assert.AreEqual(1m, evt.Status!.OrderQuantity);
        Assert.AreEqual("137", evt.Status.WebId);
        Assert.AreEqual(DateTimeOffset.FromUnixTimeMilliseconds(1_761_800_400_123), evt.Status.ExchangeTs);
        Assert.AreEqual("2330", evt.Contract!.Code);
        Assert.IsNull(evt.Deal);
        Assert.IsTrue(evt.RawJson.StartsWith("{\"event_id\"", StringComparison.Ordinal));
    }

    [TestMethod]
    public void OrderEvent_Deal_IsRecognisedFromTheTopLevelDealFields()
    {
        var evt = (ShioajiOrderEvent)TestEvents.Parse("order_event", "order_event_deal.json");

        Assert.AreEqual("evt-0002", evt.EventId);
        Assert.AreEqual(ShioajiOrderEventType.Deal, evt.EventType);
        Assert.AreEqual("a1b2c3d4", evt.Deal!.TradeId);
        Assert.AreEqual("X000123", evt.Deal.ExchangeSeq);
        Assert.AreEqual(600.5m, evt.Deal.Price);
        Assert.AreEqual(1m, evt.Deal.Quantity);
        Assert.AreEqual(ShioajiAction.Buy, evt.Deal.Action);
        Assert.AreEqual(DateTimeOffset.FromUnixTimeMilliseconds(1_761_800_401_500), evt.Deal.Ts);
        Assert.IsNull(evt.Order);
    }

    [TestMethod]
    public void OrderEvent_DealNestedUnderADealObject_AndExplicitEventTypeWin()
    {
        const string nested = """{"event_id":"e3","event_type":"StockDeal","deal":{"trade_id":"t","price":"10.5","quantity":2,"code":"2330"}}""";

        var evt = (ShioajiOrderEvent)Parse("order_event", nested).GetValueOrThrow();

        Assert.AreEqual(ShioajiOrderEventType.Deal, evt.EventType);
        Assert.AreEqual(10.5m, evt.Deal!.Price);

        const string orderByName = """{"event_id":"e4","event_type":"FuturesOrder","trade_id":"t","exchange_seq":"x","price":1,"quantity":1}""";

        Assert.AreEqual(ShioajiOrderEventType.Order, ((ShioajiOrderEvent)Parse("order_event", orderByName).GetValueOrThrow()).EventType);

        const string unknownType = """{"event_id":"e5","event_type":"Something"}""";

        Assert.AreEqual(ShioajiOrderEventType.Unknown, ((ShioajiOrderEvent)Parse("order_event", unknownType).GetValueOrThrow()).EventType);
    }

    // 官方型別註記允許 event_id 是 ""(沒有識別碼的紀錄),server 也把非字串值正規化成 ""。
    // The official type note allows an empty event_id (records without an ID), and the server normalises non-string
    // values to "".
    [TestMethod]
    [DataRow("""{"event_id":"","order":{"id":"x"}}""")]
    [DataRow("""{"event_id":"   ","order":{"id":"x"}}""")]
    [DataRow("""{"event_id":null,"order":{"id":"x"}}""")]
    [DataRow("""{"order":{"id":"x"}}""")]
    public void OrderEvent_WithoutAnEventId_IsStillDelivered_WithAnEmptyId(string json)
    {
        var evt = (ShioajiOrderEvent)Parse("order_event", json).GetValueOrThrow();

        Assert.AreEqual(string.Empty, evt.EventId);
        Assert.AreEqual("x", evt.Order!.Id);
        Assert.AreEqual(json, evt.RawJson);
    }

    // 2026-11-02 盤中模擬實測的外形:{"state":"StockOrder","data":{"StockOrder":{...}}}。
    // The shape measured in the simulation during the session on 2026-11-02.
    [TestMethod]
    public void OrderEvent_MeasuredEnvelope_IsUnwrapped()
    {
        var evt = (ShioajiOrderEvent)TestEvents.Parse("order_event", "order_event_order_measured.json");

        Assert.AreEqual("v1:SO:A1EGUotUq:BSlPhVA:7", evt.EventId);
        Assert.AreEqual(ShioajiOrderEventType.Order, evt.EventType);
        Assert.AreEqual("New", evt.Operation!.OpType);
        Assert.AreEqual("02FD97", evt.Order!.Id);
        Assert.AreEqual(ShioajiAction.Buy, evt.Order.Action);
        Assert.AreEqual(2135m, evt.Order.Price);
        Assert.AreEqual(1m, evt.Order.Quantity);
        Assert.AreEqual("TTPRBT", evt.Order.CustomField);
        Assert.AreEqual(ShioajiOrderLot.Common, evt.Order.OrderLot);
        Assert.AreEqual("9A95", evt.Order.Account!.BrokerId);
        Assert.AreEqual("02FD97", evt.Status!.Id);
        Assert.AreEqual(1m, evt.Status.OrderQuantity);
        Assert.AreEqual(0m, evt.Status.CancelQuantity);
        Assert.IsNotNull(evt.Status.ExchangeTs);
        Assert.AreEqual("2330", evt.Contract!.Code);
        Assert.IsNull(evt.Deal);
        Assert.IsTrue(evt.RawJson.StartsWith("{\"state\":\"StockOrder\"", StringComparison.Ordinal), "RawJson 保留含包裝的原文");
    }

    [TestMethod]
    public void OrderEvent_DealEnvelope_IsUnwrappedAndTypedByState()
    {
        const string json = """{"state":"StockDeal","data":{"StockDeal":{"event_id":"v1:SD:x:1","trade_id":"02FD97","seqno":"02FD97","ordno":"1A14CC","exchange_seq":"X1","broker_id":"9A95","account_id":"1234567","action":"Buy","code":"2330","order_cond":"Cash","order_lot":"Common","price":2135.0,"quantity":1,"web_id":"137","custom_field":"TTPRBT","ts":1793584043.5}}}""";

        var evt = (ShioajiOrderEvent)Parse("order_event", json).GetValueOrThrow();

        Assert.AreEqual("v1:SD:x:1", evt.EventId);
        Assert.AreEqual(ShioajiOrderEventType.Deal, evt.EventType);
        Assert.AreEqual("02FD97", evt.Deal!.TradeId);
        Assert.AreEqual(2135m, evt.Deal.Price);
    }

    [TestMethod]
    [DataRow("""{"data":{"StockOrder":{"event_id":"e","order":{"id":"x"}}}}""", ShioajiOrderEventType.Order)]
    [DataRow("""{"state":"Other","data":{"StockDeal":{"event_id":"e","trade_id":"t","exchange_seq":"s","price":1,"quantity":1}}}""", ShioajiOrderEventType.Unknown)]
    [DataRow("""{"state":"StockOrder","data":{"event_id":"e","order":{"id":"x"}}}""", ShioajiOrderEventType.Order)]
    public void OrderEvent_EnvelopeWithoutAMatchingState_StillFindsTheBody(string json, ShioajiOrderEventType expected)
    {
        var evt = (ShioajiOrderEvent)Parse("order_event", json).GetValueOrThrow();

        Assert.AreEqual("e", evt.EventId);
        Assert.AreEqual(expected, evt.EventType);
    }

    [TestMethod]
    public void OrderEvent_ADealWithoutAnEventId_IsStillADeal()
    {
        var evt = (ShioajiOrderEvent)Parse("order_event", """{"event_id":"","trade_id":"t","exchange_seq":"x","price":10,"quantity":1,"code":"2330"}""").GetValueOrThrow();

        Assert.AreEqual(string.Empty, evt.EventId);
        Assert.AreEqual(ShioajiOrderEventType.Deal, evt.EventType);
        Assert.AreEqual("t", evt.Deal!.TradeId);
    }

    [TestMethod]
    public void OrderEvent_ADealWithoutAPriceIsNotADeal_ButTheEventStillArrives()
    {
        var evt = (ShioajiOrderEvent)Parse("order_event", """{"event_id":"e","trade_id":"t","exchange_seq":"x","quantity":1}""").GetValueOrThrow();

        Assert.IsNull(evt.Deal);
    }

    [TestMethod]
    [DataRow("heartbeat", "")]
    [DataRow("heartbeat", "{}")]
    [DataRow("HEARTBEAT", "{\"ts\":1}")]
    [DataRow("ping", "pong")]
    [DataRow("", "{\"anything\":1}")]
    [DataRow("   ", "")]
    [DataRow("keepalive", "not json at all")]
    [DataRow("keepalive", "[1,2,3]")]
    [DataRow("keepalive", "")]
    public void Heartbeats_AreRecognisedInEveryFormTheDocumentationLeavesOpen(string name, string data)
    {
        var result = Parse(name, data);

        Assert.IsTrue(result.IsSuccess);

        var heartbeat = (ShioajiHeartbeat)result.GetValueOrThrow();

        Assert.AreEqual(name.Trim(), heartbeat.EventName);
        Assert.AreEqual(data, heartbeat.RawData, "the original text must be kept");
        Assert.AreEqual(Received, heartbeat.ReceivedAt);
    }

    [TestMethod]
    public void UnknownEventNameWithAJsonObject_IsPassedThroughVerbatim()
    {
        var result = Parse("kbar", """{"code":"2330","note":"later"}""");

        var unknown = (ShioajiUnknownEvent)result.GetValueOrThrow();

        Assert.AreEqual("kbar", unknown.EventName);
        Assert.AreEqual("""{"code":"2330","note":"later"}""", unknown.RawData);
    }

    [TestMethod]
    public void KnownEventNameWithoutAJsonObject_IsAFailure_NotAHeartbeat()
    {
        foreach (var data in new[] { "garbage", "", "[1]", "42" })
        {
            var result = Parse("tick_stk", data);

            Assert.IsTrue(result.IsFailure, data);
            Assert.AreEqual(ShioajiErrorCodes.StreamMalformedEvent, result.Error.Code);
            Assert.AreEqual("tick_stk", result.Error.Data![ShioajiErrorDataKeys.EventName]);
        }
    }

    [TestMethod]
    public void MissingRequiredFields_AreFailures_NeverZero()
    {
        Assert.AreEqual(
            ShioajiErrorCodes.MissingField,
            Parse("tick_stk", """{"code":"2330","date":"2026-10-30","time":"09:00:00"}""").Error!.Code);
        Assert.AreEqual(
            ShioajiErrorCodes.MissingField,
            Parse("tick_stk", """{"date":"2026-10-30","time":"09:00:00","close":1}""").Error!.Code);
        Assert.AreEqual(
            ShioajiErrorCodes.MissingField,
            Parse("tick_stk", """{"code":"2330","close":1}""").Error!.Code);
        Assert.AreEqual(
            ShioajiErrorCodes.MissingField,
            Parse("quote_idx", """{"code":"IX0001","date":"2026-10-30","time":"09:00:00"}""").Error!.Code);
    }

    [TestMethod]
    public void QuoteIdx_WithAnUnreadableTime_IsStillDelivered_UsingTheArrivalTime()
    {
        // 實測的格式(Date + Time)讀得懂;這條退路是給「server 又改了時間格式」用的,這裡用三種「讀不懂」代表。
        // 其餘欄位照實測的大寫開頭名字。
        // The measured format (Date + Time) is readable; this fallback is for a server that changes the time format
        // again, and three kinds of "unreadable" stand in for that here. The other fields use the measured
        // PascalCase names.
        string[] times =
        [
            "",
            "\"datetime\":1794445205000000000,",
            "\"Date\":\"12/11/2026\",\"Time\":\"9h00\",\"datetime\":\"not a time\",",
        ];

        foreach (var time in times)
        {
            var data = "{\"exchange\":\"TSE\",\"code\":\"IX0001\"," + time
                + "\"Reference\":\"42589.38\",\"Open\":\"42700.1\",\"High\":\"44046.77\",\"Low\":\"42700.05\",\"Close\":\"44041.66\","
                + "\"AmountSum\":\"604450000000\",\"Amount\":\"1200000000\",\"Volume\":3100,\"VolSum\":9870000}";

            var quote = (ShioajiQuoteIdx)Parse("quote_idx", data).GetValueOrThrow();

            Assert.IsTrue(quote.TimeIsReceivedAt, data);
            Assert.AreEqual(Received, quote.Time, "an unreadable time falls back to the arrival time");
            Assert.AreEqual("IX0001", quote.Code);
            Assert.AreEqual(44041.66m, quote.Close);
            Assert.AreEqual(42589.38m, quote.Reference);
            Assert.AreEqual(44046.77m, quote.High);
            Assert.AreEqual(604_450_000_000m, quote.TotalAmount, "AmountSum is the cumulative turnover");
            Assert.AreEqual(9_870_000m, quote.TotalVolume, "VolSum is the cumulative volume");
            Assert.AreEqual(1_200_000_000m, quote.Amount);
            Assert.IsNull(quote.PriceChg, "a change the server did not send is never derived here");
            Assert.IsNull(quote.PctChg);
        }
    }

    [TestMethod]
    public void QuoteIdx_MeasuredSample_ReadsThePascalCaseFields_AndTheTaipeiTime()
    {
        // Fixtures\quote_idx.json 是 2026-11-12 12:17:20(台北)對真 server(1.7.10,模擬環境)錄到的原文,一字未改。
        // 0.3.2 以前這份讀不出時間(缺 datetime),0.3.3 讀不出 Close(缺 close),整則事件都被丟掉。
        // Fixtures\quote_idx.json is the raw text recorded from a real server (1.7.10, simulation) at 12:17:20 Taipei
        // on 2026-11-12, unedited. Up to 0.3.2 its time could not be read (no datetime) and in 0.3.3 its Close could
        // not (no close); either way the whole event was dropped.
        var quote = (ShioajiQuoteIdx)TestEvents.Parse("quote_idx", "quote_idx.json");

        Assert.AreEqual("IX0001", quote.Code);
        Assert.AreEqual("TSE", quote.Exchange);
        Assert.IsFalse(quote.TimeIsReceivedAt);
        Assert.AreEqual(new DateTimeOffset(2026, 11, 12, 4, 17, 20, TimeSpan.Zero), quote.Time, "12:17:20 Taipei");
        Assert.AreEqual(44257.15m, quote.Reference);
        Assert.AreEqual(44180.46m, quote.Open);
        Assert.AreEqual(44525.24m, quote.High);
        Assert.AreEqual(43703.62m, quote.Low);
        Assert.AreEqual(43879m, quote.Close);
        Assert.AreEqual(68_107_190m, quote.Amount);
        Assert.AreEqual(760_210_696_450m, quote.TotalAmount);
        Assert.AreEqual(937m, quote.Volume);
        Assert.AreEqual(10_146_154m, quote.TotalVolume);
        Assert.IsNull(quote.PriceChg, "the event carries no change fields");
        Assert.IsNull(quote.PctChg);
    }

    [TestMethod]
    public void QuoteIdx_LowerCaseNames_AreStillRead_AndTheMeasuredNamesWin()
    {
        // 小寫的名字(0.1.0 的推定、Python SDK 的 QuoteIdxV1)留著當備援;兩種都在時以實測的大寫開頭為準。
        // The lower-case names (the 0.1.0 guess and the Python SDK's QuoteIdxV1) remain as a fallback; when both are
        // present the measured PascalCase ones win.
        var lower = (ShioajiQuoteIdx)Parse(
            "quote_idx",
            """{"code":"IX0001","date":"2026-10-30","time":"09:00:05","reference":2,"close":1,"total_amount":7,"amount_sum":9,"total_volume":3,"vol_sum":4,"price_chg":-1,"pct_chg":-50}""").GetValueOrThrow();

        Assert.IsFalse(lower.TimeIsReceivedAt);
        Assert.AreEqual(new DateTimeOffset(2026, 10, 30, 1, 0, 5, TimeSpan.Zero), lower.Time);
        Assert.AreEqual(1m, lower.Close);
        Assert.AreEqual(2m, lower.Reference);
        Assert.AreEqual(7m, lower.TotalAmount);
        Assert.AreEqual(3m, lower.TotalVolume);
        Assert.AreEqual(-1m, lower.PriceChg);
        Assert.AreEqual(-50m, lower.PctChg);

        var both = (ShioajiQuoteIdx)Parse(
            "quote_idx",
            """{"code":"IX0001","Date":"2026-11-12","Time":"12:17:20","date":"2026-10-30","time":"09:00:05","Close":"10","close":1,"AmountSum":"70","total_amount":7,"VolSum":30,"vol_sum":4}""").GetValueOrThrow();

        Assert.AreEqual(new DateTimeOffset(2026, 11, 12, 4, 17, 20, TimeSpan.Zero), both.Time);
        Assert.AreEqual(10m, both.Close);
        Assert.AreEqual(70m, both.TotalAmount);
        Assert.AreEqual(30m, both.TotalVolume);
    }

    [TestMethod]
    public void OnlyQuoteIdx_ToleratesAnUnreadableTime()
    {
        // 股票與期貨的時間要對到撮合時刻(K 線、外內盤都靠它),讀不懂仍然是失敗。
        // Stock and futures times must be the match time (bars and the inside/outside split depend on it), so an
        // unreadable one is still a failure.
        foreach (var name in new[] { "tick_stk", "tick_fop" })
        {
            var result = Parse(name, """{"code":"2330","datetime":1794445205000000000,"close":1}""");

            Assert.IsTrue(result.IsFailure, name);
            Assert.AreEqual(ShioajiErrorCodes.MissingField, result.Error.Code, name);
        }

        Assert.IsTrue(Parse("quote_idx", """{"datetime":1794445205000000000,"close":1}""").IsFailure, "a code is still required");
    }

    [TestMethod]
    public void BookArrays_MustBeExactlyFiveNumbers()
    {
        const string head = """{"code":"2330","date":"2026-10-30","time":"09:00:00",""";

        var fourLevels = Parse("bidask_stk", head + """ "bid_price":[1,2,3,4],"bid_volume":[1,2,3,4,5],"ask_price":[1,2,3,4,5],"ask_volume":[1,2,3,4,5]}""");
        var notNumbers = Parse("bidask_stk", head + """ "bid_price":[1,2,3,4,"x"],"bid_volume":[1,2,3,4,5],"ask_price":[1,2,3,4,5],"ask_volume":[1,2,3,4,5]}""");
        var missing = Parse("bidask_fop", head + """ "bid_price":[1,2,3,4,5]}""");

        Assert.IsTrue(fourLevels.IsFailure);
        Assert.IsTrue(notNumbers.IsFailure);
        Assert.IsTrue(missing.IsFailure);
        Assert.AreEqual(ShioajiErrorCodes.MissingField, fourLevels.Error.Code);
    }

    [TestMethod]
    public void OptionalFlagsDefaultToFalse_AndUnknownTickTypesToUndetermined()
    {
        var tick = (ShioajiTickFop)Parse("tick_fop", """{"code":"TXFK6","datetime":"2026-10-30 08:45:00.5","close":23002,"tick_type":9,"chg_type":"x"}""").GetValueOrThrow();

        Assert.IsFalse(tick.Simtrade);
        Assert.AreEqual(ShioajiTickType.Undetermined, tick.TickType);
        Assert.AreEqual(ShioajiChangeType.Unknown, tick.ChgType);
        Assert.IsNull(tick.Open);
        Assert.AreEqual(new DateTimeOffset(2026, 10, 30, 0, 45, 0, 500, TimeSpan.Zero), tick.Time, "datetime is the fallback when date and time are absent");
    }

    [TestMethod]
    public void AnUnreadableTime_IsAFailure()
    {
        var result = Parse("tick_stk", """{"code":"2330","date":"nope","time":"nope","datetime":"nope","close":1}""");

        Assert.IsTrue(result.IsFailure);
    }
}
