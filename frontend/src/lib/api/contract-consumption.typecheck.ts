import { apiClient } from "./client";

async function consumeGeneratedStatusContract() {
  const { data } = await apiClient.GET("/api/status");
  if (data) {
    const service: string = data.service;
    const status: string = data.status;
    void service;
    void status;
  }

  // @ts-expect-error The generated contract has no such route.
  await apiClient.GET("/api/not-generated");
}

void consumeGeneratedStatusContract;
