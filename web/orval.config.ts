import { defineConfig } from 'orval';

export default defineConfig({
  client: {
    input: './openapi.json',
    output: {
      mode: 'split',
      target: './src/http/generated/api.ts',
      client: 'react-query',
      httpClient: 'axios',
      clean: true,
      // No baseUrl here on purpose: the base URL belongs to the custom axios
      // instance, so `NEXT_PUBLIC_API_URL` can point the app at a local API without
      // regenerating the client.
      override: {
        mutator: {
          path: './src/http/axios-instance.ts',
          name: 'customInstance'
        },
        // Endpoints get a plain function only; react-query hooks are opt-in below. The API
        // sends no operationId, so the key is orval's: verb plus path in PascalCase.
        query: { useQuery: false, useMutation: false },
        operations: {
          GetMe: { query: { useQuery: true } },
          GetMeProgress: { query: { useQuery: true } },
          GetMeProgressQuizId: { query: { useQuery: true } }
        }
      }
    }
  }
});
