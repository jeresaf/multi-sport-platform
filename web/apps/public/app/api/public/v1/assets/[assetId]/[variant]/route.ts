import { apiClient, requestHost } from "@/lib/api";
import { fetchAsset } from "@/lib/asset";

type Context = { params: Promise<{ assetId: string; variant: string }> };

export async function GET(request: Request, { params }: Context): Promise<Response> {
  const { assetId, variant } = await params;
  return fetchAsset(apiClient(), requestHost(request.headers), assetId, variant);
}
