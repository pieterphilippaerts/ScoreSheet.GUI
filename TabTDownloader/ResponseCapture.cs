using System;
using System.IO;
using System.ServiceModel.Channels;

namespace TabTDownloader
{
    // Capture the incoming entity before WCF parses the SOAP XML. Outgoing messages
    // (including login details) go directly to the standard encoder.
    internal sealed class ResponseCapture : MessageEncodingBindingElement
    {
        private readonly MessageEncodingBindingElement inner;
        private readonly Action<byte[]> receive;

        public ResponseCapture(MessageEncodingBindingElement inner, Action<byte[]> receive)
        {
            this.inner = inner;
            this.receive = receive;
        }

        public override BindingElement Clone() =>
            new ResponseCapture((MessageEncodingBindingElement)inner.Clone(), receive);

        public override MessageVersion MessageVersion
        {
            get => inner.MessageVersion;
            set => inner.MessageVersion = value;
        }

        public override T GetProperty<T>(BindingContext context) => inner.GetProperty<T>(context);

        public override IChannelFactory<TChannel> BuildChannelFactory<TChannel>(BindingContext context)
        {
            context.BindingParameters.Add(this);
            return context.BuildInnerChannelFactory<TChannel>();
        }

        public override MessageEncoderFactory CreateMessageEncoderFactory() =>
            new Factory(inner.CreateMessageEncoderFactory().Encoder, receive);

        private sealed class Factory : MessageEncoderFactory
        {
            public Factory(MessageEncoder encoder, Action<byte[]> receive) =>
                Encoder = new CaptureEncoder(encoder, receive);

            public override MessageEncoder Encoder { get; }
            public override MessageVersion MessageVersion => Encoder.MessageVersion;
        }

        private sealed class CaptureEncoder : MessageEncoder
        {
            private readonly MessageEncoder inner;
            private readonly Action<byte[]> receive;

            public CaptureEncoder(MessageEncoder inner, Action<byte[]> receive)
            {
                this.inner = inner;
                this.receive = receive;
            }

            public override string ContentType => inner.ContentType;
            public override string MediaType => inner.MediaType;
            public override MessageVersion MessageVersion => inner.MessageVersion;
            public override bool IsContentTypeSupported(string contentType) => inner.IsContentTypeSupported(contentType);

            public override Message ReadMessage(ArraySegment<byte> buffer, BufferManager manager, string contentType)
            {
                var copy = new byte[buffer.Count];
                Buffer.BlockCopy(buffer.Array!, buffer.Offset, copy, 0, copy.Length);
                receive(copy);
                return inner.ReadMessage(buffer, manager, contentType);
            }

            public override Message ReadMessage(Stream stream, int maxHeaders, string contentType)
            {
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                var bytes = copy.ToArray();
                receive(bytes);
                return inner.ReadMessage(new MemoryStream(bytes, false), maxHeaders, contentType);
            }

            public override void WriteMessage(Message message, Stream stream) => inner.WriteMessage(message, stream);

            public override ArraySegment<byte> WriteMessage(Message message, int maxSize, BufferManager manager, int offset)
                => inner.WriteMessage(message, maxSize, manager, offset);
        }
    }
}
