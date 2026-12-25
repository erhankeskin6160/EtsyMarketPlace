/**
 * Shared wire DTOs for LLM providers (OpenAI, Anthropic, Gemini, Grok, Evren)
 * and generic JSON responses so services avoid `any` while preserving runtime flexibility.
 */

export type JsonRecord = Record<string, unknown>;

export interface OpenAiToolCallWire {
  id?: string;
  type?: string;
  function?: {
    name?: string;
    arguments?: string;
  };
}

export interface OpenAiChoiceWire {
  index?: number;
  finish_reason?: string;
  message?: {
    role?: string;
    content?: string | null;
    tool_calls?: OpenAiToolCallWire[];
  };
}

export interface OpenAiChatResponseWire {
  id?: string;
  model?: string;
  success?: boolean;
  message?: string;
  content?: string;
  choices?: OpenAiChoiceWire[];
  usage?: {
    prompt_tokens?: number;
    completion_tokens?: number;
    total_tokens?: number;
    inputTokens?: number;
    outputTokens?: number;
  };
  error?: {
    message?: string;
    type?: string;
    code?: string;
  };
}

export interface OpenAiChatRequestWire {
  model: string;
  messages: unknown[];
  temperature?: number;
  max_tokens?: number;
  max_completion_tokens?: number;
  response_format?: { type: string };
  tools?: unknown[];
  tool_choice?: string | Record<string, unknown>;
  stream?: boolean;
}

export interface AiErrorEnvelope {
  name?: string;
  status?: number;
  message?: string;
  error?: {
    code?: number | string;
    status?: number | string;
    message?: string;
    errorMessage?: string;
    error?: {
      code?: number | string;
      status?: number | string;
      message?: string;
    };
  };
}

export interface AnthropicContentBlockWire {
  type?: string;
  text?: string;
  id?: string;
  name?: string;
  input?: JsonRecord;
}

export interface AnthropicMessageResponseWire {
  id?: string;
  model?: string;
  stop_reason?: string;
  content?: AnthropicContentBlockWire[];
  usage?: {
    input_tokens?: number;
    output_tokens?: number;
  };
  error?: {
    message?: string;
    type?: string;
  };
}

export interface GeminiPartWire {
  text?: string;
  inlineData?: {
    mimeType: string;
    data: string;
  };
  inline_data?: {
    mime_type: string;
    data: string;
  };
  functionCall?: {
    name: string;
    args?: JsonRecord;
  };
  functionResponse?: {
    name: string;
    response: JsonRecord;
  };
}

export interface GeminiGenerateContentResponseWire {
  candidates?: Array<{
    content?: {
      role?: string;
      parts?: GeminiPartWire[];
    };
    finishReason?: string;
  }>;
  usageMetadata?: {
    promptTokenCount?: number;
    candidatesTokenCount?: number;
    totalTokenCount?: number;
  };
  error?: {
    message?: string;
    code?: number;
    status?: string;
  };
}

export interface OpenAiContentPartWire {
  type: 'text' | 'image_url';
  text?: string;
  image_url?: {
    url: string;
    detail?: 'low' | 'high' | 'auto';
  };
}

export interface AnthropicRequestContentPartWire {
  type: 'text' | 'image' | 'document';
  text?: string;
  source?: {
    type: 'base64';
    media_type: string;
    data: string;
  };
}
