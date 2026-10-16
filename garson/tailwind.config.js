/** @type {import('tailwindcss').Config} */
export default {
  content: [
    "./index.html",
    "./src/**/*.{js,ts,jsx,tsx}",
  ],
  theme: {
    extend: {
      colors: {
        coffee: {
          dark: '#120A04',
          card: '#1B0F06',
          surface: '#251408',
          border: '#361E0D',
          gold: '#D4A373',
          goldDark: '#8C6239',
          cream: '#F5EBE0',
          latte: '#DDB892'
        }
      }
    },
  },
  plugins: [],
}
