using Elsa.Integration.ChatGpt.Model;
using System;
using System.Collections.Generic;
using System.Text;

namespace Elsa.Integration.ChatGpt
{
    public interface IChatGptClient
    {
        OpenAiResponseBody Request(OpenAiRequestBody body);

        /// <summary>
        /// Request s vicedilnym obsahem (text, obrazky, soubory) a volitelnym response_format
        /// </summary>
        OpenAiResponseBody Request(OpenAiMultimodalRequestBody body);
    }
}
