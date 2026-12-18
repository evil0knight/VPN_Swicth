using System;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace VpnDesk
{
    [DataContract]
    internal sealed class ExitCheck
    {
        [DataMember] private string ip { get; set; }
        [DataMember] private Network isp { get; set; }
        [DataMember] private Place location { get; set; }
        [DataMember] private Flags risk { get; set; }

        [DataContract] private sealed class Network
        {
            [DataMember] public string isp { get; set; }
            [DataMember] public string org { get; set; }
            [DataMember] public string asn { get; set; }
        }
        [DataContract] private sealed class Place
        {
            [DataMember] public string country { get; set; }
            [DataMember] public string city { get; set; }
        }
        [DataContract] private sealed class Flags
        {
            [DataMember] public bool? is_datacenter { get; set; }
            [DataMember] public bool? is_mobile { get; set; }
        }

        internal static string Parse(Stream stream)
        {
            var data=(ExitCheck)new DataContractJsonSerializer(typeof(ExitCheck)).ReadObject(stream);
            IPAddress address;
            if(data==null || !IPAddress.TryParse(data.ip,out address)) throw new InvalidDataException();
            bool hosting=data.risk!=null && data.risk.is_datacenter==true;
            bool mobile=data.risk!=null && data.risk.is_mobile==true;
            string kind=hosting && mobile?"标记冲突":hosting?"疑似数据中心":mobile?"疑似移动网络":"类型未确认";
            string place=data.location==null?"":data.location.country+" "+data.location.city;
            string network=data.isp==null?"":data.isp.asn+" "+(String.IsNullOrWhiteSpace(data.isp.isp)?data.isp.org:data.isp.isp);
            return address+"  ·  "+kind+"\n"+place+"   "+network;
        }

        internal static string Query()
        {
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            var request=WebRequest.CreateHttp("https://api.ipquery.io/?format=json");
            request.Proxy=WebRequest.GetSystemWebProxy();
            request.Timeout=request.ReadWriteTimeout=8000;
            request.KeepAlive=false;
            request.AllowAutoRedirect=false;
            request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using(var response=(HttpWebResponse)request.GetResponse())
            using(var input=response.GetResponseStream())
            using(var buffer=new MemoryStream())
            {
                if(response.StatusCode!=HttpStatusCode.OK) throw new InvalidDataException();
                var bytes=new byte[4096];
                int n;
                while((n=input.Read(bytes,0,bytes.Length))>0)
                {
                    if(buffer.Length+n>65536) throw new InvalidDataException();
                    buffer.Write(bytes,0,n);
                }
                buffer.Position=0;
                return Parse(buffer);
            }
        }
    }
}
