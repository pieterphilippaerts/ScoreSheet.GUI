using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using PieterP.ScoreSheet.Connector;
using PieterP.Shared.Services;
using TabTService;

namespace PieterP.ScoreSheet.IntegrationTests
{
    // Keep the generated WCF formatter and production response mapping. Replace the
    // transport before opening the channel. No HTTP transport exists in this binding.
    internal sealed class RecordedTabT : IDisposable, IRegionFinder, IConnectorFactory
    {
        internal static readonly XNamespace Api = "http://api.frenoy.net/TabTAPI";
        internal static byte[] Response(string action, params XElement[] fields)
        {
            XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
            var envelope = new XElement(soap + "Envelope",
                new XElement(soap + "Body", new XElement(Api + (action + "Response"), fields)));
            return Encoding.UTF8.GetBytes(envelope.ToString(SaveOptions.DisableFormatting));
        }

        private readonly TabTAPI_PortTypeClient client;
        public TabTConnector Connector { get; }
        public List<XElement> Requests { get; } = new();
        public bool IsVttl { get; }

        public RecordedTabT(Func<string, XElement, byte[]> reply, bool vttl = true)
        {
            IsVttl = vttl;
            ServiceLocator.RegisterInstance<IRegionFinder>(this);
            Connector = new TabTConnector();
            var field = typeof(TabTConnector).GetField("_fetcher", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException("TabTConnector._fetcher");
            client = (TabTAPI_PortTypeClient)field.GetValue(Connector);
            client.Endpoint.Address = new EndpointAddress("fixture://local/tabt");
            client.Endpoint.Binding = new CustomBinding(
                new TextMessageEncodingBindingElement { MessageVersion = MessageVersion.Soap11 },
                new FixtureTransport(request =>
                {
                    var action = request.Headers.Action;
                    using var reader = request.GetReaderAtBodyContents();
                    reader.MoveToContent();
                    var body = (XElement)XNode.ReadFrom(reader);
                    Requests.Add(body);
                    var bytes = reply(action, body);
                    return Message.CreateMessage(XmlDictionaryReader.CreateTextReader(bytes, XmlDictionaryReaderQuotas.Max),
                        int.MaxValue, MessageVersion.Soap11);
                }));
            ServiceLocator.RegisterInstance<IConnectorFactory>(this);
        }

        public Task<(IConnector?, TabTErrorCode)> Create(bool allowAnonymous = false, bool showUi = true) =>
            Task.FromResult<(IConnector?, TabTErrorCode)>((Connector, TabTErrorCode.NoError));

        public void Dispose() => client.Abort();

        private sealed class FixtureTransport : TransportBindingElement
        {
            private readonly Func<Message, Message> reply;
            public FixtureTransport(Func<Message, Message> reply) => this.reply = reply;
            public override string Scheme => "fixture";
            public override BindingElement Clone() => new FixtureTransport(reply);
            public override bool CanBuildChannelFactory<TChannel>(BindingContext context) => typeof(TChannel) == typeof(IRequestChannel);
            public override IChannelFactory<TChannel> BuildChannelFactory<TChannel>(BindingContext context) =>
                (IChannelFactory<TChannel>)(object)new Factory(reply);
        }

        private sealed class Factory : ChannelFactoryBase<IRequestChannel>
        {
            private readonly Func<Message, Message> reply;
            public Factory(Func<Message, Message> reply) => this.reply = reply;
            protected override IRequestChannel OnCreateChannel(EndpointAddress address, Uri via) => new Channel(this, address, via, reply);
            protected override void OnOpen(TimeSpan timeout) { }
            protected override IAsyncResult OnBeginOpen(TimeSpan timeout, AsyncCallback callback, object state) => Complete(true, callback, state);
            protected override void OnEndOpen(IAsyncResult result) { }
        }

        private static IAsyncResult Complete<T>(T value, AsyncCallback callback, object state)
        {
            var task = new TaskCompletionSource<T>(state);
            task.SetResult(value);
            callback?.Invoke(task.Task);
            return task.Task;
        }

        private sealed class Channel : ChannelBase, IRequestChannel
        {
            private readonly Func<Message, Message> reply;
            public EndpointAddress RemoteAddress { get; }
            public Uri Via { get; }
            public Channel(ChannelManagerBase manager, EndpointAddress address, Uri via, Func<Message, Message> reply)
                : base(manager)
            {
                RemoteAddress = address;
                Via = via;
                this.reply = reply;
            }
            public Message Request(Message message) => reply(message);
            public Message Request(Message message, TimeSpan timeout) => Request(message);
            public IAsyncResult BeginRequest(Message message, AsyncCallback callback, object state) =>
                Complete(Request(message), callback, state);
            public IAsyncResult BeginRequest(Message message, TimeSpan timeout, AsyncCallback callback, object state) =>
                BeginRequest(message, callback, state);
            public Message EndRequest(IAsyncResult result) => ((Task<Message>)result).GetAwaiter().GetResult();
            protected override void OnOpen(TimeSpan timeout) { }
            protected override void OnClose(TimeSpan timeout) { }
            protected override void OnAbort() { }
            protected override IAsyncResult OnBeginOpen(TimeSpan timeout, AsyncCallback callback, object state) => Complete(true, callback, state);
            protected override void OnEndOpen(IAsyncResult result) { }
            protected override IAsyncResult OnBeginClose(TimeSpan timeout, AsyncCallback callback, object state) => Complete(true, callback, state);
            protected override void OnEndClose(IAsyncResult result) { }
        }
    }
}
